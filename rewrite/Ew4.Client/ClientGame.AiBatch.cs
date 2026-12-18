using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Ew4.Core;
using Ew4.Legacy;

namespace Ew4.Client;

public sealed partial class ClientGame
{
    private ClientContent RoundContent => content;
    internal int RoundNavigationWorkers { get; set; } = 1;
    // After indexed target/qualification reductions, full-round desktop runs
    // favor one candidate worker in both CPU and wall time. Keep grouping opt-in.
    internal int RoundCandidateWorkers { get; set; } = 1;
    internal bool RoundVerifyWrites { get; set; }
    internal bool RoundReuseNavigation { get; set; } = true;
    internal bool RoundReadyCandidates { get; set; }
    internal int RoundGroupWorkers { get; set; } = 2;
    internal int RoundIndependentWorkers { get; set; } = 2;
    internal bool RoundIndependentActions { get; set; } = true;
    internal bool RoundIndexedFactionSettlement { get; set; } = true;
    internal Action<WorldState, WorldAiRules, AiUnitPlan, double>? RoundCandidateTrace { get; set; }
    internal Action<WorldState, WorldChange>? RoundActionTrace { get; set; }
    internal bool RoundLegacyCompact { get; set; }
    private WorldAi.StepWork? pendingAiStep;
    private PlayerAi.StepWork? pendingPlayerStep;
    private AiRoundBatchWork? pendingFactionBatch;
    private const int AiBatchBudgetMilliseconds = 48;
    private void ClearPendingAiStep()
    {
        try { pendingAiStep?.Dispose(); }
        finally
        {
            pendingAiStep = null; pendingPlayerStep?.Dispose(); pendingPlayerStep = null;
            pendingFactionBatch?.Dispose(); pendingFactionBatch = null;
        }
    }
    private bool HasPendingPlanning => pendingAiStep != null || pendingPlayerStep != null || pendingFactionBatch != null;
    private bool CanResumePlanning(WorldState world, LegacyScenarioRules rules, WorldProductionRules production) =>
        (content.Extensions.Bus.Scripts == null || content.Extensions.Bus.Scripts.SupportsPlanningQueries)
        && ParallelSafe(content.Extensions.Bus.Scripts)
        && ParallelSafe(rules.Ai.Movement.Extensions?.Scripts)
        && ParallelSafe(rules.Ai.Movement.Victory.Scripts)
        && ParallelSafe(production.Commanders?.Extensions?.Scripts)
        && ParallelSafe(rules.Turns.Extensions?.Scripts)
        && ParallelSafe(rules.Turns.Victory.Scripts)
        && ParallelSafe(rules.Battle.Combat.Extensions?.Scripts)
        && ParallelSafe(rules.Battle.Victory.Scripts)
        && PlanningScope.CanQueryStep(rules.Ai, production, rules.Turns, rules.Battle)
        && PlanningScope.CanQueryWorld(world);
    private static bool ParallelSafe(IRuleScriptRuntime? scripts) => scripts == null || scripts is ExtensionScriptRuntime;
    private IDisposable BeginAiPlanningScope(LegacyScenarioRules rules, WorldProductionRules production) =>
        PlanningScope.BeginContentStep(content.Extensions.Bus, rules.Ai, production, rules.Turns, rules.Battle);

    private static bool AiBatchBlocked(WorldState world) =>
        world.PendingDialogue != null || world.PendingOrderAction != null || world.Phase == TurnPhase.Finished;

    // Plan and simulate the complete AI phase on a private sequential world.
    // Countries still take turns in original order; the session is published
    // once the player or a scripted interaction becomes active.
    private sealed class AiRoundBatchWork : IDisposable
    {
        private readonly ClientGame owner;
        private readonly WorldState source;
        private readonly WorldAiRules initialAi;
        private readonly WorldProductionRules initialProduction;
        private readonly WorldTurnRules initialTurns;
        private WorldAi.StepWork? planner;
        private WorldAiRules? plannerAi;
        private WorldProductionRules? plannerProduction;
        private WorldTurnRules? plannerTurns;
        private WorldBattleRules? plannerBattle;
        private readonly List<WorldNotice> notices = new();
        private readonly List<WorldMovement> movements = new();
        private readonly LegacyScenarioStart captured;
        private readonly RoundWorker worker;
        private string processingFaction;
        internal bool Running => worker.Running;
        private PlayerAi.StepWork? playerPlanner;
        private bool complete;
        internal WorldState Projected { get; private set; }
        internal string ProgressFaction => Volatile.Read(ref processingFaction);
        internal int Actions { get; private set; }
        internal long SourceRevision { get; }
        internal WorldChange Change => new(Projected, notices.ToArray()) { Movements = movements.ToArray() };

        internal AiRoundBatchWork(ClientGame owner, WorldState source, WorldAiRules ai,
            WorldProductionRules production, WorldTurnRules turns, WorldBattleRules battle)
        {
            this.owner = owner; this.source = source; initialAi = ai; initialProduction = production;
            initialTurns = turns; Projected = source; SourceRevision = source.Revision;
            captured = owner.Require(); processingFaction = source.ActiveFaction;
            worker = new(Run);
        }
        internal bool Matches(WorldState world, WorldAiRules nextAi, WorldProductionRules nextProduction, WorldTurnRules nextTurns) =>
            ReferenceEquals(source, world) && ReferenceEquals(initialAi, nextAi)
            && ReferenceEquals(initialProduction, nextProduction) && ReferenceEquals(initialTurns, nextTurns);
        internal bool IsFrom(WorldState world) => ReferenceEquals(source, world);

        internal bool Advance()
        {
            if (!owner.RoundLegacyCompact) return worker.Poll();
            return AdvanceCore();
        }
        private void Run(CancellationToken cancellation)
        {
            using var round = new RoundPlanningContext(owner.RoundNavigationWorkers, cancellation,
                groupWorkers: owner.RoundGroupWorkers, independentWorkers: owner.RoundIndependentWorkers,
                indexedFactionSettlement: owner.RoundIndexedFactionSettlement);
            round.SharedNavigationReads.Dependencies.Enabled = owner.RoundReuseNavigation;
            round.SharedNavigationReads.CandidateGraph = owner.RoundReadyCandidates;
            round.Writes.Root(source);
            round.CandidateTrace = owner.RoundCandidateTrace;
            using var execution = new WorldExecutionContext();
            var rules = captured.Rules;
            using var isolated = PlanningScope.BeginIsolatedExecution(source, owner.RoundContent.Extensions.Bus,
                rules.Ai, initialProduction, rules.Turns, rules.Battle);
            using var conditions = owner.RoundContent.Extensions.Bus.Scripts?.BeginScenarioConditionBatch();
            bool verify = PlanningScope.VerifyMovementProjections;
            PlanningScope.VerifyMovementProjections = owner.RoundVerifyWrites;
            try
            {
            RuleMetrics.Count("ai.roundJob.started");
            source.Validate();
            while (!complete)
            {
                cancellation.ThrowIfCancellationRequested();
                AdvanceCore();
                worker.Checkpoint();
            }
            Projected.ValidateUncached();
            RuleMetrics.Count("ai.roundJob.completed");
            }
            finally { PlanningScope.VerifyMovementProjections = verify; }
        }
        private bool AdvanceCore()
        {
            if (complete) return true;
            var current = captured;
            var active = Projected.Factions.Single(f => f.Id == Projected.ActiveFaction);
            if (Boundary()) { complete = true; return true; }
            var rules = current.Rules;
            var production = rules.Production[active.Id];
            if (!owner.CanResumePlanning(Projected, rules, production)) { complete = true; return true; }
            using var transaction = owner.BeginAiPlanningScope(rules, production);
            if (RoundPlanningContext.Current is { } coordinator)
            {
                // A demanded plan may span slices. Its immutable source must
                // be consumed before publishing another lane's local patch.
                if (planner == null && playerPlanner == null
                    && owner.RoundIndependentActions && coordinator.IndependentFactions.TakeReady(Projected, coordinator.Versions) is { } local)
                { Apply(local); return complete; }
                if (owner.RoundIndependentActions)
                    coordinator.IndependentFactions.Pump(Projected, rules.Ai, rules.Turns, coordinator.Groups, coordinator.Versions);
            }
            if (active.Human)
            {
                if (PlayerAi.Pending(Projected))
                {
                    playerPlanner ??= new(Projected, rules.Ai, PlanningInputOwnership.HostSession, production, rules.Turns);
                    if (!playerPlanner.Advance()) return false;
                    var playerStep = playerPlanner.Result!;
                    playerPlanner.Dispose(); playerPlanner = null;
                    Apply(PlayerAi.ExecuteStep(Projected, playerStep, rules.Ai, rules.Battle, rules.Turns, production));
                    owner.movementHistory.Invalidate(Projected);
                    return complete;
                }
                playerPlanner?.Dispose(); playerPlanner = null;
                if (PlayerAi.Automatic(Projected))
                {
                    Apply(PlayerAi.BeginEnd(Projected, Projected.Revision, rules.Turns, rules.Ai));
                    return complete;
                }
                complete = true;
                return true;
            }
            playerPlanner?.Dispose(); playerPlanner = null;
            if (planner == null)
            {
                RoundPlanningContext.Current?.Navigation.Prime(Projected, rules.Ai);
                // Preserve skill/order precedence on every sequential projected state.
                var skill = WorldAi.ExecuteSkillStep(Projected, rules.Ai, production, rules.Turns, rules.Battle);
                if (skill != null) { Apply(skill); return complete; }
                plannerAi = rules.Ai; plannerProduction = production; plannerTurns = rules.Turns; plannerBattle = rules.Battle;
                planner = new(Projected, plannerAi, plannerProduction, plannerTurns, PlanningInputOwnership.HostSession,
                    owner.RoundCandidateWorkers, owner.RoundContent.Extensions.Bus, plannerBattle);
            }
            if (!planner.Advance()) return false;
            var plan = planner.Result!;
            planner.Dispose(); planner = null;
            RuleMetrics.Count("ai.roundJob.plansConsumed");
            Apply(WorldAi.ExecutePreparedStep(Projected, plan, plannerAi!, plannerProduction!, plannerTurns!, plannerBattle!));
            plannerAi = null; plannerProduction = null; plannerTurns = null; plannerBattle = null;
            return complete;
        }

        private void Apply(WorldChange action)
        {
            var before = Projected;
            var prepared = owner.PrepareChangeFrom(Projected, action, captured: captured);
            Projected = prepared.State;
            owner.RoundActionTrace?.Invoke(before, prepared);
            notices.AddRange(prepared.Notices);
            movements.AddRange(prepared.Movements);
            Actions++;
            RoundPlanningContext.Current?.Applied(before, Projected);
            Volatile.Write(ref processingFaction, Projected.ActiveFaction);
            RuleMetrics.Count("ai.roundBatch.projectedActions");
            if (Boundary()) complete = true;
        }

        private bool Boundary()
        {
            var active = Projected.Factions.Single(f => f.Id == Projected.ActiveFaction);
            return Projected.Round != source.Round
            || Projected.Phase != TurnPhase.Active || Projected.PendingDialogue != null || Projected.PendingOrderAction != null
            || StoryPlayback.Current(Projected) != null || ScenarioRules.Pending(Projected) != null
            || Projected.Outcome != BattleOutcome.Continue
            || active.Human && !PlayerAi.Pending(Projected) && !PlayerAi.Automatic(Projected);
        }

        public void Dispose()
        {
            worker.Dispose();
            planner?.Dispose(); planner = null; playerPlanner?.Dispose(); playerPlanner = null;
        }
    }

    private void CommitAiRoundBatch(AiRoundBatchWork batch)
    {
        if (batch.Actions == 0) return;
        using var phase = ClientRequestMetrics.Measure("ai.factionCommit");
        using var attribution = RuleMetrics.Attribute("commit");
        var current = Require();
        if (!batch.IsFrom(current.Session.World))
            throw new RuleViolation("ai.faction_batch_stale", "AI faction batch no longer matches the live world");
        var change = batch.Change;
        movementBase = current.Session.World;
        executedMovements = change.Movements;
        var session = SessionActions.CommitWorldBatch(current.Session, current.Session.Revision, change, batch.Actions);
        InstallSession(current, session.State, change.Notices);
        RuleMetrics.Count("ai.roundBatch.commits");
        RuleMetrics.Count("ai.roundBatch.coalescedActions", batch.Actions);
    }

    private object AiBatch(bool compact = false)
    {
        using var diagnostic = ClientRequestMetrics.Measure("ai.batch");
        using var scenarioConditions = content.Extensions.Bus.Scripts is Ew4.Legacy.ExtensionScriptRuntime
            ? content.Extensions.Bus.Scripts.BeginScenarioConditionBatch() : null;
        var timer = Stopwatch.StartNew();
        var before = Require().Session;
        int steps = 0;
        object? error = null;
        try
        {
            do
            {
                var current = Require();
                var world = current.Session.World;
                if (compact && pendingFactionBatch?.IsFrom(world) == true && !RoundLegacyCompact)
                {
                    var running = pendingFactionBatch;
                    RuleMetrics.Count("ai.roundJob.progressPolls");
                    if (!running.Advance())
                        return new { progressOnly = true, planning = true, revision = current.Session.Revision,
                            activeFaction = world.ActiveFaction, processingFaction = running.ProgressFaction,
                            pollAfterMs = 100, baseRevision = before.Revision, steps = 0 };
                    pendingFactionBatch = null;
                    using var isolated = PlanningScope.BeginIsolatedExecution(world, content.Extensions.Bus,
                        current.Rules.Ai, current.Rules.Production[world.ActiveFaction], current.Rules.Turns, current.Rules.Battle);
                    try { CommitAiRoundBatch(running); }
                    finally { running.Dispose(); }
                    steps += running.Actions;
                    RuleMetrics.Count("ai.committedSteps", running.Actions);
                    RuleMetrics.Count("ai.roundBatch.completed");
                    break;
                }
                if (steps == 0) { RuleMetrics.Count("ai.batchInputUnits", world.Units.Count); RuleMetrics.Count("ai.batchInputCells", world.Cells.Count); }
                if (AiBatchBlocked(world)) break;
                var active = world.Factions.Single(f => f.Id == world.ActiveFaction);
                var rules = current.Rules;
                var production = rules.Production[active.Id];
                bool resumable = CanResumePlanning(world, rules, production);
                bool autonomous = !active.Human || active.Id == current.Session.PlayerFaction
                    && (PlayerAi.Pending(world) || PlayerAi.Automatic(world));
                if (compact && resumable && autonomous)
                {
                    using var roundTransaction = PlanningScope.BeginContentStep(content.Extensions.Bus,
                        rules.Ai, production, rules.Turns, rules.Battle);
                    if (pendingFactionBatch == null || !pendingFactionBatch.Matches(world, rules.Ai, production, rules.Turns))
                    {
                        ClearPendingAiStep();
                        pendingFactionBatch = new(this, world, rules.Ai, production, rules.Turns, rules.Battle);
                    }
                    bool complete;
                    do { complete = pendingFactionBatch.Advance(); }
                    while (!complete && !pendingFactionBatch.Running && timer.ElapsedMilliseconds < AiBatchBudgetMilliseconds);
                    if (!complete) break;
                    var batch = pendingFactionBatch;
                    pendingFactionBatch = null;
                    try { CommitAiRoundBatch(batch); }
                    finally { batch.Dispose(); }
                    steps += batch.Actions;
                    RuleMetrics.Count("ai.committedSteps", batch.Actions);
                    RuleMetrics.Count("ai.roundBatch.completed");
                    // One response ends at the next player, event or round boundary.
                    break;
                }
                if (active.Human)
                {
                    if (active.Id != current.Session.PlayerFaction || !(PlayerAi.Pending(world) || PlayerAi.Automatic(world))) break;
                    using var playerTransaction = PlanningScope.BeginContentStep(content.Extensions.Bus,
                        rules.Ai, production, rules.Turns, rules.Battle);
                    if (compact && resumable && PlayerAi.Pending(world))
                    {
                        if (pendingPlayerStep == null || !pendingPlayerStep.Matches(world, rules.Ai, production, rules.Turns))
                        { ClearPendingAiStep(); pendingPlayerStep = new(world, rules.Ai, PlanningInputOwnership.HostSession, production, rules.Turns); }
                        bool complete;
                        do { complete = pendingPlayerStep.Advance(); }
                        while (!complete && timer.ElapsedMilliseconds < AiBatchBudgetMilliseconds);
                        if (!complete || timer.ElapsedMilliseconds >= AiBatchBudgetMilliseconds) break;
                        var plan = pendingPlayerStep.Result!;
                        ClearPendingAiStep();
                        Commit(PlayerAi.ExecuteStep(world, plan, rules.Ai, rules.Battle, rules.Turns, production));
                        movementHistory.Invalidate(Require().Session.World);
                    }
                    else
                    {
                        ClearPendingAiStep();
                        using (ClientRequestMetrics.Measure("ai.playerStep")) AdvancePlayerAi(presentation: false);
                    }
                    steps++;
                    RuleMetrics.Count("ai.committedSteps");
                    RuleMetrics.Count("ai.playerAiSteps");
                    if (Require().Session.World.ActiveFaction != before.World.ActiveFaction) break;
                    continue;
                }
                using var transaction = PlanningScope.BeginContentStep(content.Extensions.Bus,
                    rules.Ai, production, rules.Turns, rules.Battle);
                RuleMetrics.Count(resumable ? "ai.resumableSlices" : "ai.extensionSlices");
                ClearPendingAiStep();
                // Uncertified extensions use the original single-action boundary.
                var change = WorldAi.ExecuteNextStep(world, rules.Ai, production, rules.Turns, rules.Battle);
                using (ClientRequestMetrics.Measure("ai.commit")) Commit(change);
                steps++;
                RuleMetrics.Count("ai.committedSteps");
                if (Require().Session.World.ActiveFaction != before.World.ActiveFaction) break;
            } while (steps < 32 && timer.ElapsedMilliseconds < AiBatchBudgetMilliseconds);
        }
        catch (Exception e) when (e is RuleViolation or IOException or JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or OverflowException)
        {
            if (pendingFactionBatch is { Actions: > 0 } partial)
            {
                pendingFactionBatch = null;
                try { CommitAiRoundBatch(partial); }
                finally { partial.Dispose(); }
                steps += partial.Actions;
            }
            ClearPendingAiStep();
            // Earlier steps may already be committed; always return their latest state with the error.
            error = new { code = e is RuleViolation rule ? rule.Code : "client.failure", message = e.Message };
        }
        var next = Require().Session;
        // Only opt-in fast playback may omit intermediate pictures. Player control,
        // event and error boundaries still return the full state.
        if (compact && error == null && (steps > 0 || HasPendingPlanning) && !AiBatchBlocked(next.World)
            && next.World.Phase == TurnPhase.Active && next.World.Round == before.World.Round
            && next.PlayerFaction == before.PlayerFaction
            && (!next.World.Factions.Single(f => f.Id == next.World.ActiveFaction).Human
                || PlayerAi.Pending(next.World) || PlayerAi.Automatic(next.World))
            && next.World.Factions.Select(f => (f.Id, f.Name, f.Human, f.Appearance))
                .SequenceEqual(before.World.Factions.Select(f => (f.Id, f.Name, f.Human, f.Appearance))))
            return new { progressOnly = true, planning = HasPendingPlanning, revision = next.Revision,
                activeFaction = next.World.ActiveFaction, processingFaction = pendingFactionBatch?.ProgressFaction ?? next.World.ActiveFaction,
                pollAfterMs = 100, baseRevision = before.Revision, steps };
        ClearPendingAiStep();
        return new { state = View(cellDeltaFrom: compact || steps == 0 ? null : before.World), baseRevision = before.Revision, steps, error };
    }
}
