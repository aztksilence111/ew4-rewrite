using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Ew4.Core;

public sealed record AiStepPlan(AiProductionPlan Production, AiUnitPlan? Unit, AiDeployCommand? Commander = null);

public static partial class WorldAi
{
    public static WorldChange ExecuteNextStep(WorldState state, WorldAiRules ai, WorldProductionRules production,
        WorldTurnRules turns, WorldBattleRules battle)
    {
        using var step = PlanningScope.Begin(ai, production, turns, battle, snapshots: true);
        using var diagnostic = RuleMetrics.Measure("ai.step");
        WorldActions.Ready(state, state.Revision);
        ai.Validate(); production.Validate(); turns.Validate();
        // Skills already take precedence over production and movement. Resolve them before
        // doing ordinary planning whose result would otherwise be discarded.
        return TrySkillAction(state, ai, battle)
            ?? ExecutePlannedStep(state, PlanStep(state, ai, production, turns), ai, production, turns, battle);
    }

    public static AiStepPlan PlanStep(WorldState state, WorldAiRules ai, WorldProductionRules production, WorldTurnRules turns)
    {
        using var planning = PlanningScope.Begin(ai, production, turns, snapshots: true);
        using var diagnostic = RuleMetrics.Measure("ai.planning");
        RuleMetrics.Count("ai.normalPlans");
        using var work = new StepWork(state, ai, production, turns);
        while (!work.Advance()) { }
        return work.Result!;
    }

    internal sealed class StepWork(WorldState source, WorldAiRules ai, WorldProductionRules production, WorldTurnRules turns,
        PlanningInputOwnership ownership = PlanningInputOwnership.Caller, int candidateWorkers = 1,
        RuleEventBus? candidateContent = null, WorldBattleRules? candidateBattle = null) : PlanningWork<AiStepPlan>(source, ownership)
    {
        private WorldState state => State;
        private int stage;
        private AiProductionPlan? attempt;
        private WorldState? projected;
        private IReadOnlyList<UnitState>? units;
        private int unitIndex;
        private UnitWork? unitWork;
        private LayerWork? layerWork;
        private GroupAiController? ownedGroupController;
        private long unitStarted;
        private readonly List<AiCandidate<WorldAiCommand>> candidates = RoundPlanningContext.Current?.Candidates ?? new();
        private IEnumerator<AiProductionPlan?>? productionWork;
        private readonly int candidateWorkerCount = Math.Clamp(candidateWorkers, 1, Math.Min(8, Environment.ProcessorCount));
        private sealed record CandidateResult(AiCandidateKind Kind, AiUnitPlan Plan, IReadOnlyDictionary<string, double>? Phases,
            IReadOnlyDictionary<string, long>? Counts, long Allocated);
        protected override void Release()
        {
            try { productionWork?.Dispose(); }
            finally
            {
                productionWork = null; unitWork?.Dispose(); unitWork = null;
                layerWork?.Dispose(); layerWork = null;
                ownedGroupController?.Dispose(); ownedGroupController = null;
            }
        }
        internal bool Matches(WorldState world, WorldAiRules nextAi, WorldProductionRules nextProduction, WorldTurnRules nextTurns) =>
            MatchesSource(world) && ReferenceEquals(ai, nextAi) && ReferenceEquals(production, nextProduction) && ReferenceEquals(turns, nextTurns);
        protected override bool AdvanceCore()
        {
            if (Result != null) return true;
            PlanningScope.ReadyForPlanning(state);
            if (productionWork == null) ai.Validate();
            if (stage == 0)
            {
                if (WorldDiplomacy.Dormant(state, state.ActiveFaction, ai.NeutralCamps))
                { Result = new(new(state.Revision, state.AiRandomState, state.AiRandomState, null, null), null); return true; }
                if (state.Factions.Single(faction => faction.Id == state.ActiveFaction).Human
                    && units == null && candidateWorkerCount > 1 && candidateContent != null && candidateBattle != null
                    && RoundPlanningContext.Current is { } coordinator && coordinator.SharedNavigationReads.CandidateGraph)
                {
                    var queries = PlanningScope.Queries(state)!;
                    units = queries.OwnedUnits.GetValueOrDefault(state.ActiveFaction) ?? Array.Empty<UnitState>();
                    while (unitIndex < units.Count && ai.Behaviors.TryGetValue(units[unitIndex].Behavior, out var behavior)
                        && !AiPlanning.Requests(behavior, new(units[unitIndex].RemainingMovement, units[unitIndex].Morale.Effective,
                            units[unitIndex].Combatant.ConstructionTurns, units[unitIndex].Acted)).Eligible) unitIndex++;
                    bool collect = RuleMetrics.Enabled;
                    var readyWorld = state;
                    var readyCancellation = RoundPlanningContext.CurrentCancellation;
                    coordinator.CandidateDag.PrepareCurrent(state, ai, unitIndex < units.Count ? units[unitIndex] : null, (node, unit) => {
                        var shared = queries.CandidateWorkerFork(unit, ai);
                        return coordinator.CandidatePool(candidateWorkerCount).Submit(() => SolveAheadUnit(readyWorld, node, unit, shared,
                            coordinator.SharedNavigationReads, readyCancellation, collect), speculative: true);
                    });
                }
                productionWork ??= ProductionSequence(state, ai, production, turns).GetEnumerator();
                bool more;
                using (RuleMetrics.Measure("ai.productionPlan")) more = productionWork.MoveNext();
                RuleMetrics.Count("ai.productionSlices");
                if (more && productionWork.Current == null) return false;
                attempt = (more ? productionWork.Current : null)
                    ?? throw new InvalidOperationException("Production sequence did not complete");
                productionWork.Dispose(); productionWork = null;
                if (attempt.Command != null) { Result = new(attempt, null); return true; }
                // Failed production consumed private draws; subsequent planning starts from that state.
                projected = PlanningScope.WithAiRandomState(state, attempt.FinalRandomState);
                stage = 1; return false;
            }
            if (stage == 1)
            {
                AiDeployCommand? commander;
                using (RuleMetrics.Measure("ai.commanderPlan"))
                    commander = production.Commanders == null ? null : PlanCommander(projected!, production.Commanders, production.CommanderScoring);
                if (commander != null) { Result = new(attempt!, null, commander); return true; }
                var factionState = state.Factions.Single(faction => faction.Id == state.ActiveFaction);
                if (!factionState.Human && PlanningScope.Queries(projected!) != null)
                {
                    var controller = RoundPlanningContext.Current?.Groups ?? (ownedGroupController ??= new GroupAiController());
                    layerWork = new(projected!, ai, controller);
                    stage = 3; return false;
                }
                units ??= PlanningScope.Queries(state)?.OwnedUnits.GetValueOrDefault(state.ActiveFaction)
                    ?? state.Units.Where(u => u.Owner == state.ActiveFaction).OrderBy(u => u.Cell).ThenBy(u => u.Id, StringComparer.Ordinal).ToArray();
                stage = 2; return false;
            }
            if (stage == 3)
            {
                bool done;
                using (RuleMetrics.Measure("ai.layerWork")) done = layerWork!.Advance();
                if (!done) return false;
                Result = new(attempt!, layerWork!.Result);
                layerWork.Dispose(); layerWork = null;
                return true;
            }
            if (unitWork == null)
            {
                while (unitIndex < units!.Count)
                {
                    var unit = units[unitIndex++];
                    if (ai.Behaviors.TryGetValue(unit.Behavior, out var behavior)
                        && !AiPlanning.Requests(behavior, new(unit.RemainingMovement, unit.Morale.Effective, unit.Combatant.ConstructionTurns, unit.Acted)).Eligible) continue;
                    var candidate = new UnitWork(projected!, unit.Id, ai, candidates);
                    if (candidateWorkerCount > 1 && candidate.RequestedKinds.Length > 1
                        && candidateContent != null && candidateBattle != null)
                    {
                        var start = RoundPlanningContext.Current?.CandidateTrace == null ? 0 : Stopwatch.GetTimestamp();
                        var parallel = AdvanceCandidateKinds(candidate, unit);
                        if (start != 0) RoundPlanningContext.Current?.CandidateTrace?.Invoke(projected!, ai, parallel,
                            (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency);
                        candidate.Dispose();
                        if (parallel.Candidates.Count > 0) { Result = new(attempt!, parallel); return true; }
                        continue;
                    }
                    unitStarted = RoundPlanningContext.Current?.CandidateTrace == null ? 0 : Stopwatch.GetTimestamp();
                    unitWork = candidate; break;
                }
                if (unitWork == null) { Result = new(attempt!, null); return true; }
            }
            bool complete;
            using (RuleMetrics.Measure("ai.unitWork")) complete = unitWork.Advance();
            if (!complete) return false;
            if (unitStarted != 0)
                RoundPlanningContext.Current?.CandidateTrace?.Invoke(projected!, ai, unitWork.Result!,
                    (Stopwatch.GetTimestamp() - unitStarted) * 1000d / Stopwatch.Frequency);
            if (unitWork.Result!.Candidates.Count > 0) { Result = new(attempt!, unitWork.Result); return true; }
            unitWork.Dispose(); unitWork = null; return false;
        }
        private AiUnitPlan AdvanceCandidateKinds(UnitWork sourceWork, UnitState unit)
        {
            var parentCancellation = RoundPlanningContext.CurrentCancellation;
            bool collectWorkerMetrics = RuleMetrics.Enabled;
            var kinds = sourceWork.RequestedKinds;
            RuleMetrics.Count("ai.roundJob.candidateParallelGroups");
            RuleMetrics.Count("ai.roundJob.candidateParallelTasks", kinds.Length);
            var parentRound = RoundPlanningContext.Current;
            if (parentRound == null) throw new InvalidOperationException("Parallel candidate jobs require an owned round context");
            var ready = parentRound.SharedNavigationReads.CandidateGraph ? parentRound.CandidateDag.Take(projected!, unit, ai) : null;
            if (!parentRound.ValidatedWorlds.Contains(projected!)) projected!.Validate();
            parentRound.ValidatedWorlds.Add(projected!);
            WorldAi.PrimeCandidateReadFacts(projected!, unit, ai);
            var sourceQueries = PlanningScope.Queries(projected!) ?? throw new InvalidOperationException("Parallel candidates require a prepared world index");
            var sharedIndexes = sourceQueries.CandidateWorkerFork(unit, ai);
            if (kinds.Any(kind => kind is AiCandidateKind.TacticalMove or AiCandidateKind.StrategicAdvance))
            {
                var context = WorldActions.MovementContext(projected!, unit, ai.Movement);
                var map = new HexMap(projected!.Width, projected.Height);
                var search = WorldUnitLayers.Air(projected, unit)
                    ? ai.Movement.Search with { AllowFirstStepOverdraw = false, AllowOverdrawnEntry = false }
                    : ai.Movement.Search;
                var range = parentRound!.Navigation.Reachable(map, context.Cells, unit.Cell, context.Actor, search);
                parentRound.SharedNavigationReads.Publish(map, context.Cells, unit.Cell, context.Actor, search, range);
                RuleMetrics.Count("ai.roundJob.candidateSharedIndexPrime");
            }
            using var phase = RuleMetrics.Measure("ai.roundJob.candidateParallelWait");
            var pool = parentRound.CandidatePool(candidateWorkerCount);
            var tasks = kinds.Where(kind => ready?.Plans.ContainsKey(kind) != true).Select(kind => pool.Submit(() =>
                SolveCandidateKind(unit, kind, sharedIndexes, parentRound.SharedNavigationReads, parentCancellation, collectWorkerMetrics))).ToArray();
            var solved = Task.WhenAll(tasks).GetAwaiter().GetResult();
            var byKind = solved.ToDictionary(result => result.Kind);
            var result = new List<AiCandidate<WorldAiCommand>>();
            ulong finalRandom = projected!.AiRandomState;
            foreach (var kind in kinds)
            {
                var plan = ready != null && ready.Plans.TryGetValue(kind, out var cached) ? cached : byKind[kind].Plan;
                foreach (var candidate in plan.Candidates)
                    result.Add(plan.ExpectedRevision == projected!.Revision ? candidate
                        : new(candidate.Action with { ExpectedRevision = projected!.Revision }, candidate.Score));
                if (kind == AiCandidateKind.StrategicAdvance) finalRandom = plan.FinalRandomState;
            }
            if (sourceWork.Eligible && result.Count == 0) result.Add(new(new AiHoldCommand(projected.Revision, unit.Id), 0));
            foreach (var item in solved)
            {
                if (item.Phases != null && item.Counts != null) RuleMetrics.Merge(item.Phases, item.Counts);
                RuleMetrics.Count("ai.roundJob.candidateWorkerAllocatedBytes", item.Allocated);
            }
            RuleMetrics.Count("ai.roundJob.candidateKindPlans");
            RuleMetrics.Count("ai.roundJob.candidateKindsSolved", solved.Length);
            return new(projected.Revision, unit.Id, projected.AiRandomState, finalRandom, result.ToArray());
        }
        private CandidateResult SolveCandidateKind(UnitState unit, AiCandidateKind kind, PlanningQueries sharedIndexes,
            RoundNavigationReadCache? sharedNavigation, CancellationToken cancellation, bool collectMetrics)
        {
            var candidateState = projected!;
            using var metrics = collectMetrics ? RuleMetrics.Begin() : null;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            using var round = new RoundPlanningContext(1, cancellation, sharedNavigation);
            round.SeedWorkerQueries(candidateState, sharedIndexes.CandidateWorkerFork(unit, ai));
            using var execution = new WorldExecutionContext();
            using var isolated = PlanningScope.BeginIsolatedExecution(candidateState, candidateContent!, ai, production, turns, candidateBattle!);
            round.ValidatedWorlds.Add(candidateState);
            candidateState.Validate();
            using var taskContext = new PlanningTaskContext(candidateState, detached: false);
            using var task = PlanningScope.BeginTask(taskContext);
            using var scope = PlanningScope.BeginContentStep(candidateContent!, ai, production, turns, candidateBattle!);
            using var conditions = candidateContent!.Scripts?.BeginScenarioConditionBatch();
            using var phase = RuleMetrics.Measure("ai.parallelUnitWork");
            using var work = new UnitWork(candidateState, unit.Id, ai, onlyKind: kind, fallbackOnEmpty: false);
            while (!work.Advance()) cancellation.ThrowIfCancellationRequested();
            phase?.Dispose();
            return new(kind, work.Result!, metrics?.Snapshot(), metrics?.Counts(), GC.GetAllocatedBytesForCurrentThread() - allocated);
        }
        private ReadyCandidateBundle SolveAheadUnit(WorldState candidateState, RoundCandidateDag.Node node, UnitState unit, PlanningQueries sharedIndexes,
            RoundNavigationReadCache sharedNavigation, CancellationToken cancellation, bool collectMetrics)
        {
            node.Check();
            using var metrics = collectMetrics ? RuleMetrics.Begin() : null;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            using var round = new RoundPlanningContext(1, cancellation, sharedNavigation);
            round.SeedWorkerQueries(candidateState, sharedIndexes);
            using var execution = new WorldExecutionContext();
            using var isolated = PlanningScope.BeginIsolatedExecution(candidateState, candidateContent!, ai, production, turns, candidateBattle!);
            round.ValidatedWorlds.Add(candidateState);
            using var taskContext = new PlanningTaskContext(candidateState, detached: false);
            using var task = PlanningScope.BeginTask(taskContext);
            using var scope = PlanningScope.BeginContentStep(candidateContent!, ai, production, turns, candidateBattle!);
            using var conditions = candidateContent!.Scripts?.BeginScenarioConditionBatch();
            var plans = new Dictionary<AiCandidateKind, AiUnitPlan>();
            var kinds = AiPlanning.Requests(ai.Behaviors[unit.Behavior], new(unit.RemainingMovement, unit.Morale.Effective,
                unit.Combatant.ConstructionTurns, unit.Acted)).Kinds;
            foreach (var kind in kinds.Where(kind => kind != AiCandidateKind.StrategicAdvance))
            {
                node.Check(); cancellation.ThrowIfCancellationRequested();
                using var work = new UnitWork(candidateState, unit.Id, ai, onlyKind: kind, fallbackOnEmpty: false);
                while (!work.Advance()) { node.Check(); cancellation.ThrowIfCancellationRequested(); }
                if (work.Result!.FinalRandomState != candidateState.AiRandomState)
                    throw new InvalidOperationException("A ready deterministic task consumed AI random draws");
                plans.Add(kind, work.Result);
            }
            RuleMetrics.Count("ai.dag.solved");
            return new(plans, metrics?.Snapshot(), metrics?.Counts(), GC.GetAllocatedBytesForCurrentThread() - allocated);
        }
    }

    public static WorldChange ExecuteStep(WorldState state, AiStepPlan plan, WorldAiRules ai, WorldProductionRules production,
        WorldTurnRules turns, WorldBattleRules battle) => ExecuteStepCore(state, plan, ai, production, turns, battle, false);

    internal static WorldChange? ExecuteSkillStep(WorldState state, WorldAiRules ai, WorldProductionRules production,
        WorldTurnRules turns, WorldBattleRules battle)
    {
        WorldActions.Ready(state, state.Revision);
        ai.Validate(); production.Validate(); turns.Validate();
        return TrySkillAction(state, ai, battle);
    }
    internal static WorldChange ExecutePreparedStep(WorldState state, AiStepPlan plan, WorldAiRules ai, WorldProductionRules production,
        WorldTurnRules turns, WorldBattleRules battle) => ExecuteStepCore(state, plan, ai, production, turns, battle, true);

    private static WorldChange ExecuteStepCore(WorldState state, AiStepPlan plan, WorldAiRules ai, WorldProductionRules production,
        WorldTurnRules turns, WorldBattleRules battle, bool skillsChecked)
    {
        using var execution = PlanningScope.Begin(ai, production, turns, battle, snapshots: true);
        using var diagnostic = RuleMetrics.Measure("ai.step");
        WorldActions.Ready(state, plan.Production.ExpectedRevision);
        ai.Validate(); production.Validate(); turns.Validate();
        if (state.AiRandomState != plan.Production.InitialRandomState)
            throw new RuleViolation("ai.step_stale_random", "AI random state changed after planning");
        return (!skillsChecked ? TrySkillAction(state, ai, battle) : null) ?? ExecutePlannedStep(state, plan, ai, production, turns, battle);
    }

    // Filter actual unit bindings, including traits/equipment and pending passive followups.
    // This enumeration lives only for this step; ownership, cooldowns and bindings may change next step.
    internal static IEnumerable<(UnitState Source, ExtensionSkill Skill, SkillSlot Slot)> SkillCandidates(WorldState state, RuleEventBus bus,
        bool includeActive = true)
    {
        var units = !includeActive && !bus.HasPassiveAiManeuvers
            ? FrozenWorldUnits.Grants(state.Units, "orders").Where(u => u.Owner == state.ActiveFaction)
            : PlanningScope.Queries(state)?.OwnedUnits.GetValueOrDefault(state.ActiveFaction)
                ?? state.Units.Where(u => u.Owner == state.ActiveFaction);
        return units.SelectMany(u => BoundAiSkills(state, bus, u, includeActive))
            .OrderBy(p => p.Source.Id, StringComparer.Ordinal);
    }

    private static IEnumerable<(UnitState Source, ExtensionSkill Skill, SkillSlot Slot)> BoundAiSkills(WorldState state, RuleEventBus bus, UnitState unit,
        bool includeActive)
    {
        RuleMetrics.Count("ai.skillUnits");
        foreach (var (skill, slot) in RoundPlanningContext.Current?.Bound(bus, unit.Combatant) ?? bus.Bound(unit.Combatant))
        {
            RuleMetrics.Count("ai.boundSkills");
            if (!includeActive && skill.Kind == "active") continue;
            if (skill.Maneuver != null || skill.Order != null && (skill.Kind == "active" || CommandOrders.HasPending(state, unit, skill)))
                yield return (unit, skill, slot);
        }
    }

    internal static bool HostileActiveSkillsDisabled(WorldState state, WorldAiRules ai)
    {
        if (!ai.DisableHostileAiActiveSkills) return false;
        var factions = PlanningScope.Queries(state)?.Factions;
        var current = factions?.GetValueOrDefault(state.ActiveFaction)
            ?? state.Factions.Single(f => f.Id == state.ActiveFaction);
        if (current.Human) return false;
        string? player = state.ScenarioPlayerFaction ?? state.Factions.FirstOrDefault(f => f.Human)?.Id;
        return player != null && WorldDiplomacy.Hostile(state, current.Id, player, ai.NeutralCamps);
    }
    private static WorldChange? TrySkillAction(WorldState state, WorldAiRules ai, WorldBattleRules battle)
    {
        var bus = battle.Combat.Extensions;
        if (bus == null || !bus.OrdersEnabled && !bus.TacticalEnabled
            || WorldDiplomacy.Dormant(state, state.ActiveFaction, ai.NeutralCamps)) return null;
        bool includeActive = !HostileActiveSkillsDisabled(state, ai);
        if (!includeActive) RuleMetrics.Count("ai.hostileActiveSkillsBlockedSteps");
        (UnitState Source, ExtensionSkill Skill, SkillSlot Slot)[] candidates;
        using (RuleMetrics.Measure("ai.skillScan")) candidates = SkillCandidates(state, bus, includeActive).ToArray();
        RuleMetrics.Count("ai.skillCandidates", candidates.Length);
        if (candidates.Length == 0) { RuleMetrics.Count("ai.skillSkipped"); return null; }
        if (bus.OrdersEnabled)
        {
            WorldChange? orderChange;
            using (RuleMetrics.Measure("ai.orders"))
                orderChange = CommandOrders.AiAction(state, bus, ai.Movement, battle, candidates.Where(p => p.Skill.Order != null));
            if (orderChange != null) { RuleMetrics.Count("ai.skillsExecuted"); return orderChange; }
        }
        using var maneuverDiagnostic = RuleMetrics.Measure("ai.maneuvers");
        var map = new HexMap(state.Width, state.Height);
        var money = state.Factions.Single(f => f.Id == state.ActiveFaction).Resources;
        foreach (var (source, skill, slot) in candidates.Where(p => p.Skill.Maneuver != null))
        {
            if (state.ExtensionState.TryGetValue(TacticalSkills.CooldownKey(source, skill, slot.InstanceId), out long ready) && ready > state.Round
                || skill.Cost.Money > 0 && money.Money < skill.Cost.Money || skill.Cost.Industry > 0 && money.Industry < skill.Cost.Industry || skill.Cost.Food > 0 && money.Food < skill.Cost.Food
                || !TacticalSkills.CanActivate(state, source)
                || !state.Units.Any(e => !WorldDiplomacy.Allied(state, e.Owner, source.Owner) && map.Distance(e.Cell, source.Cell) <= skill.Range + 2)) continue;
            var targets = state.Units.Where(t => TacticalSkills.Eligible(state, source, t, skill))
                .OrderBy(t => (double)t.Combatant.Health / t.Combatant.MaximumHealth).ThenBy(t => t.Id, StringComparer.Ordinal)
                .Take(skill.Maneuver!.MaximumOthers).Select(t => t.Id).ToArray();
            var change = WorldSkillActions.Execute(state, state.Revision, source.Id, slot.InstanceId, null, bus, ai.Movement, targets: targets);
            RuleMetrics.Count("ai.skillsExecuted");
            return change;
        }
        return null;
    }

    private static WorldChange ExecutePlannedStep(WorldState state, AiStepPlan plan, WorldAiRules ai, WorldProductionRules production,
        WorldTurnRules turns, WorldBattleRules battle)
    {
        using var diagnostic = RuleMetrics.Measure("ai.execute");
        if (plan.Production.Command != null)
        {
            if (plan.Unit != null || plan.Commander != null) throw new RuleViolation("ai.step_selection", "Step cannot execute production and a fallback command");
            using var productionTiming = RuleMetrics.Measure("ai.execute.production");
            return ExecuteProduction(state, plan.Production, production, ai);
        }
        var projected = PlanningScope.WithAiRandomState(state, plan.Production.FinalRandomState);
        if (plan.Commander != null)
        {
            if (plan.Unit != null || plan.Commander.ExpectedRevision != state.Revision || production.Commanders == null)
                throw new RuleViolation("ai.step_selection", "Invalid commander fallback command");
            return WorldCommanders.Deploy(projected, state.Revision, plan.Commander.UnitId, plan.Commander.OfferId, production.Commanders);
        }
        if (plan.Unit != null)
        {
            if (plan.Unit.ExpectedRevision != state.Revision || plan.Unit.InitialRandomState != projected.AiRandomState)
                throw new RuleViolation("ai.step_selection", "Fallback unit plan does not follow the production attempt");
            return ExecuteUnit(projected, plan.Unit, ai, battle);
        }
        using var turnDiagnostic = RuleMetrics.Measure("ai.endFaction");
        return WorldTurns.EndTurn(projected, state.Revision, turns);
    }
}
