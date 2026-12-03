using System.Diagnostics;
using System.Text.Json;
using Ew4.Core;

namespace Ew4.Client;

public sealed partial class ClientGame
{
    private WorldAi.StepWork? pendingAiStep;
    private const int AiBatchBudgetMilliseconds = 48;
    private void ClearPendingAiStep() { pendingAiStep?.Dispose(); pendingAiStep = null; }

    private static bool AiBatchBlocked(WorldState world) =>
        world.PendingDialogue != null || world.PendingOrderAction != null || world.Phase == TurnPhase.Finished;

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
                if (steps == 0) { RuleMetrics.Count("ai.batchInputUnits", world.Units.Count); RuleMetrics.Count("ai.batchInputCells", world.Cells.Count); }
                if (AiBatchBlocked(world)) break;
                var active = world.Factions.Single(f => f.Id == world.ActiveFaction);
                if (active.Human)
                {
                    if (active.Id != current.Session.PlayerFaction || !(PlayerAi.Pending(world) || PlayerAi.Automatic(world))) break;
                    using (ClientRequestMetrics.Measure("ai.playerStep")) AdvancePlayerAi(presentation: false);
                    steps++;
                    RuleMetrics.Count("ai.committedSteps");
                    RuleMetrics.Count("ai.playerAiSteps");
                    if (Require().Session.World.ActiveFaction != before.World.ActiveFaction) break;
                    continue;
                }
                var rules = current.Rules;
                var production = rules.Production[active.Id];
                bool resumable = (content.Extensions.Bus.Scripts == null || content.Extensions.Bus.Scripts.SupportsPlanningQueries)
                    && PlanningScope.CanQueryStep(rules.Ai, production, rules.Turns, rules.Battle)
                    && PlanningScope.CanQueryWorld(world);
                using var transaction = PlanningScope.BeginContentStep(content.Extensions.Bus,
                    rules.Ai, production, rules.Turns, rules.Battle);
                RuleMetrics.Count(resumable ? "ai.resumableSlices" : "ai.extensionSlices");
                if (compact && resumable)
                {
                    if (pendingAiStep == null || !pendingAiStep.Matches(world, rules.Ai, production, rules.Turns))
                    {
                        ClearPendingAiStep();
                        // Exactly once, in the same priority/order as ExecuteNextStep.
                        var skill = WorldAi.ExecuteSkillStep(world, rules.Ai, production, rules.Turns, rules.Battle);
                        if (skill != null)
                        {
                            ClearPendingAiStep();
                            using (ClientRequestMetrics.Measure("ai.commit")) Commit(skill);
                            steps++; RuleMetrics.Count("ai.committedSteps");
                            if (Require().Session.World.ActiveFaction != before.World.ActiveFaction) break;
                            continue;
                        }
                        pendingAiStep = new(world, rules.Ai, production, rules.Turns);
                    }
                    bool complete;
                    do { complete = pendingAiStep.Advance(); }
                    while (!complete && timer.ElapsedMilliseconds < AiBatchBudgetMilliseconds);
                    if (!complete) break;
                    // Leave execution/commit for a fresh request when planning exhausted the slice.
                    if (timer.ElapsedMilliseconds >= AiBatchBudgetMilliseconds) break;
                    var plan = pendingAiStep.Result!;
                    ClearPendingAiStep();
                    var change = WorldAi.ExecutePreparedStep(world, plan, rules.Ai, production, rules.Turns, rules.Battle);
                    using (ClientRequestMetrics.Measure("ai.commit")) Commit(change);
                }
                else
                {
                    ClearPendingAiStep();
                    // Keep the ordinary commit, event, settlement and autosave boundaries for every step.
                    var change = WorldAi.ExecuteNextStep(world, rules.Ai, production, rules.Turns, rules.Battle);
                    using (ClientRequestMetrics.Measure("ai.commit")) Commit(change);
                }
                steps++;
                RuleMetrics.Count("ai.committedSteps");
                if (Require().Session.World.ActiveFaction != before.World.ActiveFaction) break;
            } while (steps < 32 && timer.ElapsedMilliseconds < AiBatchBudgetMilliseconds);
        }
        catch (Exception e) when (e is RuleViolation or IOException or JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or OverflowException)
        {
            ClearPendingAiStep();
            // Earlier steps may already be committed; always return their latest state with the error.
            error = new { code = e is RuleViolation rule ? rule.Code : "client.failure", message = e.Message };
        }
        var next = Require().Session;
        // Only opt-in fast playback may omit intermediate pictures. Player control,
        // event and error boundaries still return the full state.
        if (compact && error == null && (steps > 0 || pendingAiStep != null) && !AiBatchBlocked(next.World)
            && next.World.Phase == TurnPhase.Active && next.World.Round == before.World.Round
            && next.PlayerFaction == before.PlayerFaction
            && !next.World.Factions.Single(f => f.Id == next.World.ActiveFaction).Human
            && next.World.Factions.Select(f => (f.Id, f.Name, f.Human, f.Appearance))
                .SequenceEqual(before.World.Factions.Select(f => (f.Id, f.Name, f.Human, f.Appearance))))
            return new { progressOnly = true, planning = pendingAiStep != null, revision = next.Revision, activeFaction = next.World.ActiveFaction, baseRevision = before.Revision, steps };
        ClearPendingAiStep();
        return new { state = View(cellDeltaFrom: compact || steps == 0 ? null : before.World), baseRevision = before.Revision, steps, error };
    }
}
