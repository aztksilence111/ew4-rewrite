using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public static partial class WorldAi
{
    // A layer decides responsibilities once, then this resumable executor
    // materializes only the selected responsibility for a ready unit.
    // AiUnitPlan is the existing command envelope, not a second planner.
    internal sealed class LayerWork : IDisposable
    {
        private readonly WorldState world;
        private readonly WorldAiRules rules;
        private readonly GroupAiController controller;
        private readonly IReadOnlyList<(UnitState Unit, GroupAiController.Mission Mission)> ready;
        private int index;
        private UnitState? current;
        private IEnumerator<AiCandidate<AiMoveCommand>?>? combatMoves;
        private AiCandidate<WorldAiCommand>? best;
        private readonly int tacticalBatchSize;
        internal AiUnitPlan? Result { get; private set; }
        internal LayerWork(WorldState world, WorldAiRules rules, GroupAiController controller,
            IReadOnlyCollection<string>? allowedUnits = null, int tacticalBatchSize = 8)
        {
            this.world = world; this.rules = rules; this.controller = controller;
            this.tacticalBatchSize = Math.Clamp(tacticalBatchSize, 1, 8);
            ready = controller.Ready(world, rules, allowedUnits);
        }
        private void Finish(UnitState unit, WorldAiCommand action, long score = 1)
        {
            Result = new(world.Revision, unit.Id, world.AiRandomState, world.AiRandomState,
                new[] { new AiCandidate<WorldAiCommand>(action, score) });
            RuleMetrics.Count("ai.layers.commandsIssued");
        }
        internal bool Advance()
        {
            using var timing = RuleMetrics.Measure("ai.layers.advance");
            if (Result != null) return true;
            RoundPlanningContext.CheckCancellation();
            if (combatMoves != null)
            {
                using var tacticalTiming = RuleMetrics.Measure("ai.layers.tacticalSlice");
                bool completed = false;
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int slice = 0; slice < tacticalBatchSize; slice++)
                {
                    RoundPlanningContext.CheckCancellation();
                    // Each candidate keeps its original interpreter scope and
                    // order. Only the outer planning yield is coalesced.
                    using var conditions = rules.Movement.Extensions?.Scripts?.BeginScenarioConditionBatch();
                    if (!combatMoves.MoveNext()) { completed = true; break; }
                    if (combatMoves.Current is { } candidate && (best == null || candidate.Score > best.Score))
                        best = new(candidate.Action, candidate.Score);
                    RuleMetrics.Count("ai.layers.tacticalIterations");
                    if (System.Diagnostics.Stopwatch.GetTimestamp() - started >= System.Diagnostics.Stopwatch.Frequency / 500) break;
                }
                RuleMetrics.Count("ai.layers.tacticalBatches");
                if (!completed) return false;
                combatMoves.Dispose(); combatMoves = null;
                if (best != null) { Finish(current!, best.Action, best.Score); return true; }
                // No tactical move: use the layer's assigned advance goal.
                var mission = ready[index - 1].Mission;
                var advance = rules.Behaviors[current!.Behavior].StrategicAdvance
                    ? AssignedMove(world, current!, controller.Goals(world, current!, mission), rules) : null;
                Finish(current!, advance ?? new AiHoldCommand(world.Revision, current!.Id));
                return true;
            }
            if (index >= ready.Count) return true;
            var assignment = ready[index++];
            var unit = current = assignment.Unit;
            var layer = assignment.Mission.Layer;
            if (!rules.Behaviors.TryGetValue(unit.Behavior, out var behavior))
                throw new RuleViolation("ai.behavior", "Unmapped group AI behavior");
            RuleMetrics.Count("ai.layers.executed." + layer);
            if (layer == AiUnitLayer.Recover && world.Cells[unit.Cell] is { BuildingKind: not null, Environment: 0 } shelter
                && shelter.Owner == unit.Owner)
            { Finish(unit, new AiHoldCommand(world.Revision, unit.Id)); return true; }
            // Actual callbacks may change the local battlefield. Their normal
            // tactical operation remains available inside the one layer chain.
            bool pure = PureMoveQueries(world, unit, rules);
            bool tactical = layer is AiUnitLayer.Front or AiUnitLayer.Defend || !pure;
            var taskGoals = layer == AiUnitLayer.Front && pure
                ? controller.Goals(world, unit, assignment.Mission).ToHashSet() : null;
            if (unit.Combatant.ConstructionTurns == 0 && !unit.Acted && tactical)
            {
                using var strikeTiming = RuleMetrics.Measure("ai.layers.initialStrike");
                var strikes = StrikeCandidates(world, unit.Id, rules, taskGoals);
                int selected = AiPlanning.Best(strikes);
                if (selected >= 0) { Finish(unit, strikes[selected].Action, strikes[selected].Score); return true; }
            }
            if (rules.DefendOrders.TryGetValue(unit.Id, out var defend))
            {
                var plan = DefendCandidates(world, unit, defend, rules);
                int selected = AiPlanning.Best(plan.Candidates);
                Finish(unit, selected >= 0 ? plan.Candidates[selected].Action : new AiHoldCommand(world.Revision, unit.Id));
                return true;
            }
            if (layer == AiUnitLayer.Reserve || unit.RemainingMovement == 0 || unit.Morale.Effective == -3)
            { Finish(unit, new AiHoldCommand(world.Revision, unit.Id)); return true; }
            if (tactical && behavior.TacticalMove && unit.RemainingMovement > 0)
            {
                best = null; combatMoves = TacticalMoveSequence(world, unit.Id, rules, taskGoals).GetEnumerator();
                return false;
            }
            var command = behavior.StrategicAdvance ? AssignedMove(world, unit, controller.Goals(world, unit, assignment.Mission), rules) : null;
            Finish(unit, command ?? new AiHoldCommand(world.Revision, unit.Id));
            return true;
        }
        public void Dispose() { combatMoves?.Dispose(); combatMoves = null; }
    }

    internal static WorldAiCommand? LocalAssignedMove(WorldState world, UnitState unit, IReadOnlyList<int> goals,
        HashSet<int> owned, WorldAiRules rules)
    {
        if (unit.Acted || unit.RemainingMovement < 1 || unit.Morale.Effective == -3
            || !rules.Behaviors[unit.Behavior].StrategicAdvance || !rules.Strategy.Behaviors.TryGetValue(unit.Behavior, out var behavior)
            || behavior.Weight == AiStrategyBehavior.Zero) return null;
        var map = new HexMap(world.Width, world.Height);
        var range = WorldActions.MovementRange(world, unit, rules.Movement);
        bool human = (PlanningScope.Queries(world)?.Factions[unit.Owner]
            ?? world.Factions.Single(faction => faction.Id == unit.Owner)).Human;
        foreach (int goal in goals)
        {
            int origin = map.Distance(unit.Cell, goal);
            int destination = range.Keys.Where(cell => cell != unit.Cell && owned.Contains(cell)
                && !world.Cells[cell].Terrain.Sea && world.Cells[cell].Environment == 0
                && map.Distance(cell, goal) < origin && (!behavior.AdjacentOnly || map.Distance(unit.Cell, cell) <= 1)
                && range[cell].Path.All(step => owned.Contains(step) && !world.Cells[step].Terrain.Sea)
                && (!human || range[cell].Path.Skip(1).All(step => !TerritorialJurisdictions.IsCenter(world.Cells[step])))
                && WorldUnitLayers.HasSpace(world, unit.Combatant.Profile, unit.Owner, cell, unit.Id))
                .OrderBy(cell => map.Distance(cell, goal)).ThenByDescending(cell => range[cell].Remaining)
                .ThenBy(cell => PositionTieKey(map, unit, cell)).DefaultIfEmpty(-1).First();
            if (destination >= 0) return new AiStrategicCommand(world.Revision, unit.Id, destination, goal, false);
        }
        return null;
    }

    private static WorldAiCommand? AssignedMove(WorldState world, UnitState unit, IReadOnlyList<int> goals, WorldAiRules rules)
    {
        using var timing = RuleMetrics.Measure("ai.layers.assignedMove");
        if (goals.Count == 0 || unit.RemainingMovement < 1 || unit.Morale.Effective == -3) return null;
        if (!rules.Strategy.Behaviors.TryGetValue(unit.Behavior, out var strategy))
            throw new RuleViolation("ai.strategy_behavior", "Unmapped strategic behavior");
        if (strategy.Weight == AiStrategyBehavior.Zero) return null;
        var map = new HexMap(world.Width, world.Height);
        bool air = WorldUnitLayers.Air(world, unit);
        var queries = PlanningScope.Queries(world);
        foreach (bool purchase in rules.Strategy.Transport != null && !unit.Transport
            && WorldSupportActions.CanBuyTransport(world, unit.Id, rules.Strategy.Transport) ? new[] { false, true } : new[] { false })
        {
            var mover = purchase ? unit with { Transport = true } : unit;
            var context = WorldActions.MovementContext(world, mover, rules.Movement);
            var search = air ? rules.Movement.Search with { AllowFirstStepOverdraw = false, AllowOverdrawnEntry = false }
                : rules.Movement.Search;
            var range = RoundPlanningContext.Current?.Navigation.Reachable(map, context.Cells, unit.Cell, context.Actor, search)
                ?? Movement.Reachable(map, context.Cells, unit.Cell, context.Actor, search);
            if (range.Count < 2) continue;
            var landings = range.Keys.OrderBy(cell => cell).ToArray();
            // These predicates are independent of the chosen task goal. Keep
            // the full landing set for search termination/heuristics, and use
            // this filtered list only for the unchanged final selection.
            var eligibleLandings = landings.Where(cell => cell != unit.Cell
                && WorldUnitLayers.HasSpace(world, unit.Combatant.Profile, unit.Owner, cell, unit.Id)
                && (!rules.Strategy.Landing.AvoidHazards || world.Cells[cell].Environment <= 0)
                && (!strategy.AdjacentOnly || map.Distance(unit.Cell, cell) <= 1)
                && !(world.Cells[cell].Owner is { } owner && owner != unit.Owner
                    && world.Cells[cell].BuildingKind is { } building && WorldDiplomacy.Allied(world, unit.Owner, owner)
                    && (rules.Strategy.Landing.ReservedAlliedBuildings.Contains(building)
                        || !rules.Strategy.Landing.AllowDistantAlliedLanding && map.Distance(unit.Cell, cell) > 1))).ToArray();
            RuleMetrics.Count("ai.layers.landingEligibilityPrepared", landings.Length);
            int[]? components = null;
            foreach (int goal in goals)
            {
                RoundPlanningContext.CheckCancellation();
                if (goal < 0 || goal >= world.Cells.Count || goal == unit.Cell) continue;
                var occupants = queries?.Occupants.GetValueOrDefault(goal) ?? world.Units.Where(value => value.Cell == goal).ToArray();
                bool occupiedEnemy = occupants.Any(target => WorldDiplomacy.Hostile(world, unit.Owner, target.Owner, rules.NeutralCamps)
                    && WorldUnitLayers.CanAttack(world, unit, target));
                int maxRange = checked(unit.Combatant.MaximumRange + (rules.Movement.Extensions?.PresetRangeCeiling ?? 0));
                var terrain = (RoundPlanningContext.Current?.AssignedGoalTerrain ?? new AssignedGoalTerrainCache())
                    .Get(world, unit, goal, maxRange, occupiedEnemy, mover.Transport, rules.Tactics.NavalCategory);
                var endpoints = terrain.Where(cell => WorldUnitLayers.HasSpace(world, unit.Combatant.Profile, unit.Owner, cell, unit.Id)
                        && (!occupiedEnemy || map.Distance(cell, goal) >= unit.Combatant.Profile.MinimumRange
                            && map.Distance(cell, goal) <= CommandOrders.MaximumRangeAt(world, unit, cell, rules.Movement.Extensions)))
                    .ToArray();
                if (endpoints.Length == 0) continue;
                long budget = Math.Max(64L, 3L * context.Actor.FullBudget);
                var distances = RoundPlanningContext.Current?.Navigation.DistancesForAdvance(map, context.Cells, endpoints,
                        context.Actor, search, unit.Cell, landings, budget)
                    ?? Movement.DistancesForAdvance(map, context.Cells, endpoints, context.Actor, search,
                        unit.Cell, landings, budget);
                if (!distances.TryGetValue(unit.Cell, out long origin))
                {
                    // Continue the same assigned task with a wider budget.
                    // This does not reopen the old all-target unit planner.
                    components ??= RoundPlanningContext.Current?.Navigation.Components(map, context.Cells, context.Actor, search)
                        ?? Movement.Components(map, context.Cells, context.Actor, search);
                    if (!endpoints.Any(cell => components[cell] == components[unit.Cell])) continue;
                    distances = RoundPlanningContext.Current?.Navigation.DistancesForAdvance(map, context.Cells, endpoints,
                        context.Actor, search, unit.Cell, landings, long.MaxValue)
                        ?? Movement.DistancesForAdvance(map, context.Cells, endpoints, context.Actor, search,
                            unit.Cell, landings, long.MaxValue);
                    if (!distances.TryGetValue(unit.Cell, out origin)) continue;
                    RuleMetrics.Count("ai.layers.assignedRouteExpanded");
                }
                int destination = -1; long bestDistance = long.MaxValue;
                foreach (int cell in eligibleLandings)
                {
                    if (!distances.TryGetValue(cell, out long distance) || distance >= origin) continue;
                    if (distance < bestDistance || distance == bestDistance && destination >= 0
                        && PositionTieKey(map, unit, cell) < PositionTieKey(map, unit, destination))
                    { destination = cell; bestDistance = distance; }
                }
                if (destination >= 0)
                {
                    RuleMetrics.Count("ai.layers.assignedRouteSearches");
                    return new AiStrategicCommand(world.Revision, unit.Id, destination, goal, purchase);
                }
            }
        }
        return null;
    }
}
