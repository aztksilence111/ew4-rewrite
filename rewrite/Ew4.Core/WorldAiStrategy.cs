using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Ew4.Core;

public sealed record AiStrategicBehavior(AiStrategyBehavior Weight, bool AdjacentOnly = false);
public sealed record WorldStrategyRules
{
    public AiStrategyRules Scoring { get; init; } = new();
    public AiStrategyLandingRules Landing { get; init; } = new();
    public int ThreatRadius { get; init; } = 4;
    public long TransportScorePenalty { get; init; } = 20;
    public TransportPurchaseRules? Transport { get; init; }
    public IReadOnlyDictionary<string, AiStrategicBehavior> Behaviors { get; init; } = new Dictionary<string, AiStrategicBehavior>
    {
        ["default"] = new(AiStrategyBehavior.VariedHalf), ["0"] = new(AiStrategyBehavior.VariedHalf),
        ["1"] = new(AiStrategyBehavior.Full), ["2"] = new(AiStrategyBehavior.VariedQuarter, true), ["3"] = new(AiStrategyBehavior.Zero)
    };
    public void Validate()
    {
        Scoring.Validate(); Landing.Validate(); Transport?.Purchase.Validate();
        if (ThreatRadius < 0 || TransportScorePenalty < 0
            || Behaviors.Any(p => string.IsNullOrWhiteSpace(p.Key) || !Enum.IsDefined(typeof(AiStrategyBehavior), p.Value.Weight))
            || Transport != null && Transport.ExcludedCategories.Any(string.IsNullOrWhiteSpace))
            throw new RuleViolation("ai.strategy_configuration", "Invalid world strategic policy");
    }
}
public sealed record AiStrategicCommand(long ExpectedRevision, string UnitId, int Destination, int GoalCell, bool BuyTransport) : WorldAiCommand(ExpectedRevision, UnitId);
public sealed record AiStrategyPlan(long ExpectedRevision, string UnitId, ulong InitialRandomState, ulong FinalRandomState,
    IReadOnlyList<AiCandidate<AiStrategicCommand>> Candidates)
{
    public IReadOnlyList<int> ReadCells { get; init; } = Array.Empty<int>();
    public IReadOnlyList<string> ReadUnits { get; init; } = Array.Empty<string>();
}

public static partial class WorldAi
{
    // Retain every near objective and every tie at the sixth-nearest distance
    // in each target class. Distant goals stay available as a later fallback.
    private static HashSet<(string Opponent, int Cell)> StrategicGoalShortlist(HexMap map, int origin,
        IReadOnlyList<(string Opponent, int Cell, bool HasUnit)> goals)
    {
        var keep = new HashSet<(string Opponent, int Cell)>();
        Span<int> nearestOccupied = stackalloc int[6];
        Span<int> nearestEmpty = stackalloc int[6];
        nearestOccupied.Fill(int.MaxValue);
        nearestEmpty.Fill(int.MaxValue);
        foreach (var goal in goals)
        {
            int distance = map.Distance(origin, goal.Cell);
            Span<int> nearest = goal.HasUnit ? nearestOccupied : nearestEmpty;
            for (int i = 0; i < nearest.Length; i++)
            {
                if (distance >= nearest[i]) continue;
                for (int j = nearest.Length - 1; j > i; j--) nearest[j] = nearest[j - 1];
                nearest[i] = distance;
                break;
            }
        }
        int occupiedThreshold = nearestOccupied[^1], emptyThreshold = nearestEmpty[^1];
        foreach (var goal in goals)
        {
            int distance = map.Distance(origin, goal.Cell);
            int threshold = goal.HasUnit ? occupiedThreshold : emptyThreshold;
            if (distance <= 8 || distance <= threshold) keep.Add((goal.Opponent, goal.Cell));
        }
        RuleMetrics.Count("ai.strategy.shortlistedGoals", keep.Count);
        RuleMetrics.Count("ai.strategy.deferredGoals", goals.Count - keep.Count);
        return keep;
    }

    private static ulong PositionTieKey(HexMap map, UnitState unit, int cell)
    {
        // Deterministic without consuming either gameplay RNG or preferring a
        // compass direction across units. Only resolves otherwise equal value.
        ulong key = 14695981039346656037UL;
        foreach (char ch in unit.Id) key = unchecked((key ^ ch) * 1099511628211UL);
        key = unchecked((key ^ (uint)(cell % map.Width - unit.Cell % map.Width)) * 1099511628211UL);
        key = unchecked((key ^ (uint)(cell / map.Width - unit.Cell / map.Width)) * 1099511628211UL);
        key = unchecked((key ^ (key >> 30)) * 0xbf58476d1ce4e5b9UL);
        key = unchecked((key ^ (key >> 27)) * 0x94d049bb133111ebUL);
        return key ^ (key >> 31);
    }

    public static AiStrategyPlan StrategicCandidates(WorldState state, string unitId, WorldAiRules rules) =>
        StrategicCandidates(state, unitId, rules, shortlistTargets: true, fullSearchFallback: false);

    private static AiStrategyPlan StrategicCandidates(WorldState state, string unitId, WorldAiRules rules,
        bool shortlistTargets, bool fullSearchFallback)
    {
        using var planning = PlanningScope.Begin(rules);
        var faction = WorldActions.Ready(state, state.Revision);
        rules.Validate();
        var unit = PlanningScope.Queries(state) is { } prepared ? prepared.Units.GetValueOrDefault(unitId)
            : state.Units.SingleOrDefault(u => u.Id == unitId);
        if (unit == null || unit.Owner != faction.Id) throw new RuleViolation("ai.unit", "Unknown active faction unit");
        if (rules.DefendOrders.TryGetValue(unit.Id, out var defend)) return DefendCandidates(state, unit, defend, rules);
        if (!rules.Strategy.Behaviors.TryGetValue(unit.Behavior, out var behavior))
            throw new RuleViolation("ai.strategy_behavior", "Unmapped strategic behavior");
        var random = new AiRandom(state.AiRandomState);
        var result = new List<AiCandidate<AiStrategicCommand>>();
        if (unit.RemainingMovement < 1 || unit.Combatant.Profile.Movement < 1 || unit.Morale.Effective == -3 || behavior.Weight == AiStrategyBehavior.Zero)
            return new(state.Revision, unitId, state.AiRandomState, random.State, result);
        var map = new HexMap(state.Width, state.Height);
        bool layered = WorldUnitLayers.Enabled(state), air = WorldUnitLayers.Air(state, unit);
        var queries = PlanningScope.Queries(state);
        var factions = queries?.Factions ?? state.Factions.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var allOccupants = queries?.Occupants ?? state.Units.GroupBy(u => u.Cell).ToDictionary(g => g.Key, g => g.ToArray());
        var occupants = layered
            ? queries?.LayeredOccupants(unit.Combatant.Profile)
                ?? state.Units.Where(u => WorldUnitLayers.Same(state, unit, u)).GroupBy(u => u.Cell).ToDictionary(g => g.Key, g => g.ToArray())
            : allOccupants;
        var terrainTargets = shortlistTargets && queries != null && RoundPlanningContext.Current?.SharedNavigationReads.IndexedTargets == true
            && state.Cells is FrozenWorldCells frozen ? frozen.StrategicTargets(state.Width, state.Height) : null;
        var targetCells = terrainTargets == null ? queries?.Targets : null;
        if (terrainTargets == null && targetCells == null)
        {
            var targets = state.Factions.ToDictionary(f => f.Id, _ => new HashSet<int>(), StringComparer.Ordinal);
            for (int i = 0; i < state.Cells.Count; i++)
                if (state.Cells[i].Owner is string owner) targets[owner].Add(i);
            foreach (var soldier in state.Units) targets[soldier.Owner].Add(soldier.Cell);
            targetCells = targets.ToDictionary(p => p.Key, p => (IReadOnlyList<int>)p.Value.OrderBy(i => i).ToArray(), StringComparer.Ordinal);
        }
        var summaryFacts = queries?.Ai(rules) ?? new PlanningQueries.AiQueries();
        bool sourceAtSea = layered && WorldUnitLayers.Composite(state, unit.Combatant.Profile) && state.Cells[unit.Cell].Terrain.Sea;
        bool Hostile(string owner) => WorldDiplomacy.Hostile(state, faction.Id, owner, rules.NeutralCamps) && !factions[owner].Defeated;
        var opponents = state.Factions.Where(f => Hostile(f.Id)).OrderBy(f => f.Id, StringComparer.Ordinal).ToArray();
        var hostileIds = opponents.Select(opponent => opponent.Id).ToHashSet(StringComparer.Ordinal);
        var indexed = terrainTargets?.Query(state, unit, queries!, hostileIds);
        var strategicGoals = new List<(string Opponent, int Cell, bool HasUnit)>();
        if (indexed != null) strategicGoals.AddRange(indexed.Goals);
        else
        foreach (var opponent in opponents)
            foreach (int i in targetCells![opponent.Id])
            {
                var cell = state.Cells[i];
                var stationed = layered ? (allOccupants.GetValueOrDefault(i) ?? []).Where(u => WorldUnitLayers.CanAttack(state, unit, u)).ToArray()
                    : occupants.TryGetValue(i, out var group) ? group : Array.Empty<UnitState>();
                if (!(air ? cell.Terrain.Active : cell.Terrain.CanTraverse()) || cell.Owner != opponent.Id && !stationed.Any(u => u.Owner == opponent.Id)
                    || air && !stationed.Any(u => Hostile(u.Owner)) || stationed.Length > 0 && stationed.All(u => !Hostile(u.Owner))) continue;
                strategicGoals.Add((opponent.Id, i, stationed.Length > 0));
            }
        var globalShortlist = shortlistTargets && indexed == null ? StrategicGoalShortlist(map, unit.Cell, strategicGoals)
            : strategicGoals.Select(goal => (goal.Opponent, goal.Cell)).ToHashSet();
        int deferredGoals = (indexed?.TotalGoals ?? strategicGoals.Count) - globalShortlist.Count;
        var indexedCells = indexed?.Goals.GroupBy(goal => goal.Opponent).ToDictionary(group => group.Key,
            group => (IReadOnlyList<int>)group.Select(goal => goal.Cell).OrderBy(cell => cell).ToArray(), StringComparer.Ordinal);
        if (indexed != null)
        {
            RuleMetrics.Count("ai.strategy.shortlistedGoals", globalShortlist.Count);
            RuleMetrics.Count("ai.strategy.deferredGoals", deferredGoals);
        }
        var facts = Facts(state, unit, rules);
        long threat = ThreatStrength(state, unit, rules);
        long strength = AiTactics.Strength(facts, rules.Tactics);
        var regularDestinations = new HashSet<(int Goal, int Cell)>();
        bool transportAvailable = rules.Strategy.Transport != null && WorldSupportActions.CanBuyTransport(state, unit.Id, rules.Strategy.Transport);
        foreach (bool purchase in transportAvailable ? new[] { false, true } : new[] { false })
        {
            var mover = purchase ? unit with { Transport = true } : unit;
            var context = WorldActions.MovementContext(state, mover, rules.Movement);
            int[]? components = null;
            var distanceFields = new Dictionary<string, IReadOnlyDictionary<int, long>>(StringComparer.Ordinal);
            var reachable = RoundPlanningContext.Current is { } round
                ? round.Navigation.Reachable(map, context.Cells, unit.Cell, context.Actor, rules.Movement.Search)
                : Movement.Reachable(map, context.Cells, unit.Cell, context.Actor, rules.Movement.Search);
            if (reachable.Count <= 1) continue;
            var orderedLandings = reachable.Keys.OrderBy(i => i).ToArray();
            // On the extension path, a layered cell can admit another unit even when occupied.
            bool landingMayDraw = orderedLandings.Any(i => (queries == null && layered || !occupants.ContainsKey(i))
                && (!rules.Strategy.Landing.AvoidHazards || state.Cells[i].Environment == 0)
                && (rules.Strategy.Landing.AllowDistantAlliedLanding || map.Distance(unit.Cell, i) == 1)
                && state.Cells[i] is { Owner: { } owner, BuildingKind: { } building }
                && owner != faction.Id && WorldDiplomacy.Allied(state, owner, faction.Id)
                && !rules.Strategy.Landing.ReservedAlliedBuildings.Contains(building)
                && rules.Strategy.Landing.AlliedBuildingChance.ContainsKey(building));
            var strategyUnit = new AiStrategyUnit(unit.Combatant.Health, unit.Combatant.MaximumHealth, unit.RemainingMovement,
                facts.Category == rules.Tactics.NavalCategory, mover.Transport, unit.CommanderId != null, facts.AtSea, strength, threat);
            int previousResults = result.Count;
            for (int targetPass = 0; targetPass < 1; targetPass++)
            {
                // Stable identifiers keep independent faction candidates unaffected by collection ordering.
                foreach (var opponent in opponents)
                {
                    var goals = new List<AiStrategyGoalOption>();
                    foreach (int i in indexedCells != null ? indexedCells.GetValueOrDefault(opponent.Id) ?? Array.Empty<int>() : targetCells![opponent.Id])
                    {
                        bool selected = globalShortlist.Contains((opponent.Id, i));
                        if (shortlistTargets && selected != (targetPass == 0)) continue;
                        var cell = state.Cells[i];
                        var stationed = layered ? (allOccupants.GetValueOrDefault(i) ?? []).Where(u => WorldUnitLayers.CanAttack(state, unit, u)).ToArray()
                            : occupants.TryGetValue(i, out var group) ? group : Array.Empty<UnitState>();
                        if (!(air ? cell.Terrain.Active : cell.Terrain.CanTraverse()) || cell.Owner != opponent.Id && !stationed.Any(u => u.Owner == opponent.Id)
                            || air && !stationed.Any(u => Hostile(u.Owner))) continue;
                        if (stationed.Length > 0 && stationed.All(u => !Hostile(u.Owner))) continue;
                        var layerGoalKey = (unit.Combatant.Profile.Id, sourceAtSea, i);
                        AiStrategyGoal? goal = null;
                        bool foundGoal = summaryFacts.TryGoal(i, layered ? layerGoalKey : null, out goal!);
                        if (!foundGoal)
                        {
                            long army = 0;
                            foreach (var soldier in stationed) army = checked(army + AiTactics.Strength(Facts(state, soldier, rules), rules.Tactics));
                            bool navalReachable = Enumerable.Range(0, 6).Select(d => map.Neighbor(i, d)).Any(n => n >= 0 && state.Cells[n].Terrain.CanTraverse() && state.Cells[n].Terrain.Sea);
                            goal = new AiStrategyGoal(AiTactics.Location(Site(state, i, rules), stationed.Length == 0 ? null : Facts(state, stationed[0], rules), rules.Tactics),
                                army, stationed.Length > 0, stationed.Any(u => u.Combatant.Profile.Category == rules.Tactics.NavalCategory), cell.Terrain.Sea, navalReachable);
                            summaryFacts.RememberGoal(i, layered ? layerGoalKey : null, goal);
                        }
                        if (goal != null && AiStrategy.Eligible(strategyUnit, goal, rules.Strategy.Scoring)) goals.Add(new(i, goal));
                    }
                    // Rank only this pass: distant goals do not start expensive
                    // path searches until the shared near-target pass fails.
                    foreach (var goal in goals.OrderByDescending(g => AiStrategy.Weight(strategyUnit, g.Facts,
                        map.Distance(unit.Cell, g.Cell), rules.Strategy.Scoring))
                        .ThenBy(g => map.Distance(unit.Cell, g.Cell)).ThenBy(g => PositionTieKey(map, unit, g.Cell)))
                    {
                    RoundPlanningContext.CheckCancellation();
                    // SelectDestination can consume draws at allied buildings. Only skip
                    // nonpositive goals when no reachable landing can consume one.
                    if (!landingMayDraw)
                    {
                        long? earlyWeight = null;
                        try
                        {
                            long rawWeight = AiStrategy.Weight(strategyUnit, goal.Facts, map.Distance(unit.Cell, goal.Cell), rules.Strategy.Scoring);
                            earlyWeight = queries == null && purchase ? checked(rawWeight - rules.Strategy.TransportScorePenalty) : rawWeight;
                        }
                        catch (OverflowException) { } // Preserve the original exception boundary for unreachable or duplicate goals.
                        if (earlyWeight <= 0) continue;
                    }
                    var endpoints = new List<int>();
                    // HexMap.Within preserves ascending cell order, including edge maps.
                    int maximumRange = checked(unit.Combatant.MaximumRange + (rules.Movement.Extensions?.PresetRangeCeiling ?? 0));
                    foreach (int i in goal.Facts.HasUnit ? map.Within(goal.Cell, maximumRange, true) : new[] { goal.Cell })
                    {
                        var cell = state.Cells[i];
                        if (!(air ? cell.Terrain.Active : cell.Terrain.CanTraverse())
                            || (layered ? !WorldUnitLayers.HasSpace(state, unit.Combatant.Profile, unit.Owner, i, unit.Id) : occupants.ContainsKey(i) && i != unit.Cell)
                            || !air && (strategyUnit.Naval && !cell.Terrain.Sea || !strategyUnit.Naval && cell.Terrain.Sea && !mover.Transport)) continue;
                        int d = map.Distance(i, goal.Cell);
                        if (i == goal.Cell && !goal.Facts.HasUnit || goal.Facts.HasUnit && d >= unit.Combatant.Profile.MinimumRange
                            && d <= CommandOrders.MaximumRangeAt(state, unit, i, rules.Movement.Extensions))
                            endpoints.Add(i);
                    }
                    if (endpoints.Count == 0) continue;
                    if (components == null)
                    {
                        var roundContext = RoundPlanningContext.Current;
                        if (roundContext?.SharedNavigationReads.TryComponents(map, context.Cells, context.Actor, rules.Movement.Search, out var sharedComponents) == true)
                        { components = sharedComponents; RuleMetrics.Count("ai.roundJob.candidateSharedComponents"); }
                        else components = roundContext?.Navigation.Components(map, context.Cells, context.Actor, rules.Movement.Search)
                            ?? Movement.Components(map, context.Cells, context.Actor, rules.Movement.Search);
                    }
                    if (!endpoints.Any(cell => components[cell] == components[unit.Cell])) continue;
                    string fieldKey = string.Join(",", endpoints);
                    if (!distanceFields.TryGetValue(fieldKey, out var distances))
                    {
                        if (distanceFields.Count >= 8) distanceFields.Clear();
                        // Keep all work in the bounded goal search. The explicit
                        // no-progress fallback is the only unbounded entry.
                        long searchLimit = !fullSearchFallback && map.Count >= 512
                            ? Math.Max(64L, 3L * context.Actor.FullBudget) : long.MaxValue;
                        distances = RoundPlanningContext.Current?.Navigation.DistancesForAdvance(map, context.Cells, endpoints,
                            context.Actor, rules.Movement.Search, unit.Cell, orderedLandings, searchLimit)
                            ?? Movement.DistancesForAdvance(map, context.Cells, endpoints,
                                context.Actor, rules.Movement.Search, unit.Cell, orderedLandings, searchLimit);
                        RuleMetrics.Count(searchLimit == long.MaxValue
                            ? "ai.strategy.unboundedGoalSearches" : "ai.strategy.boundedGoalSearches");
                        distanceFields[fieldKey] = distances;
                    }
                    if (!distances.TryGetValue(unit.Cell, out long sourceDistance)) continue;
                    var landings = new List<AiStrategyDestination>();
                    foreach (int index in orderedLandings)
                    {
                        if (index == unit.Cell || !distances.TryGetValue(index, out long distance) || distance >= sourceDistance) continue;
                        var cell = state.Cells[index];
                        bool allied = cell.Owner != null && cell.Owner != faction.Id && WorldDiplomacy.Allied(state, cell.Owner, faction.Id);
                        landings.Add(new(index, distance, map.Distance(unit.Cell, index),
                            layered ? !WorldUnitLayers.HasSpace(state, unit.Combatant.Profile, unit.Owner, index, unit.Id) : occupants.ContainsKey(index),
                            air ? 0 : cell.Environment, air ? false : allied, air ? null : cell.BuildingKind));
                    }
                    int chosen = AiStrategy.SelectDestination(landings, behavior.AdjacentOnly, rules.Strategy.Landing, random.Next,
                        (candidate, previous) => candidate.OriginDistance < previous.OriginDistance
                            || candidate.OriginDistance == previous.OriginDistance
                            && PositionTieKey(map, unit, candidate.Cell) < PositionTieKey(map, unit, previous.Cell));
                    if (chosen < 0) continue;
                    int destination = landings[chosen].Cell;
                    if (purchase && regularDestinations.Contains((goal.Cell, destination))) continue;
                    long weight = AiStrategy.Weight(strategyUnit, goal.Facts, map.Distance(unit.Cell, goal.Cell), rules.Strategy.Scoring);
                    if (purchase) weight = checked(weight - rules.Strategy.TransportScorePenalty);
                    if (weight <= 0) continue;
                    weight = AiStrategy.ApplyBehavior(weight, behavior.Weight, random.Next(AiStrategy.RandomBound(weight, behavior.Weight)));
                    if (weight > 0)
                    {
                        result.Add(new(new(state.Revision, unitId, destination, goal.Cell, purchase), weight));
                        if (!purchase) regularDestinations.Add((goal.Cell, destination));
                        break;
                    }
                    }
                }
                if (result.Count > previousResults) break;
            }
        }
        if (shortlistTargets && deferredGoals > 0 && result.Count == 0)
        {
            RuleMetrics.Count("ai.strategy.globalFallback");
            return StrategicCandidates(state, unitId, rules, shortlistTargets: false, fullSearchFallback: false);
        }
        if (!fullSearchFallback && result.Count == 0)
        {
            RuleMetrics.Count("ai.strategy.fullSearchRetries");
            return StrategicCandidates(state, unitId, rules, shortlistTargets: false, fullSearchFallback: true);
        }
        // The shortlist threshold depends on the complete opposing ownership
        // target lists; retain those read dependencies so distant territory
        // changes cannot leave a speculative shortlist stale.
        var readCells = RoundPlanningContext.Current != null ? Array.Empty<int>() : opponents.SelectMany(opponent => targetCells![opponent.Id])
            .Concat(strategicGoals.Select(goal => goal.Cell)).Distinct().OrderBy(cell => cell).ToArray();
        var readCellSet = readCells.ToHashSet();
        var readUnits = RoundPlanningContext.Current != null ? Array.Empty<string>() : state.Units.Where(soldier => !WorldDiplomacy.Allied(state, unit.Owner, soldier.Owner)
                || readCellSet.Contains(soldier.Cell))
            .Select(soldier => soldier.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        return new AiStrategyPlan(state.Revision, unitId, state.AiRandomState, random.State, result.ToArray())
            { ReadCells = readCells, ReadUnits = readUnits };
    }

    private static AiStrategyPlan DefendCandidates(WorldState state, UnitState unit, AiDefendOrder order, WorldAiRules rules)
    {
        var result = new List<AiCandidate<AiStrategicCommand>>();
        var map = new HexMap(state.Width, state.Height);
        if (order.Center >= map.Count) throw new RuleViolation("ai.defend_center", "AI defense center is outside the map");
        if (map.Distance(unit.Cell, order.Center) <= order.Radius || unit.RemainingMovement < 1
            || unit.Morale.Effective == -3 || unit.Acted) return new(state.Revision, unit.Id, state.AiRandomState, state.AiRandomState, result);
        var context = WorldActions.MovementContext(state, unit, rules.Movement);
        var reachable = WorldActions.MovementRange(state, unit, rules.Movement);
        bool air = WorldUnitLayers.Air(state, unit), naval = unit.Combatant.Profile.Category == rules.Tactics.NavalCategory;
        var goals = map.Within(order.Center, order.Radius, true).Where(i => (air ? state.Cells[i].Terrain.Active : state.Cells[i].Terrain.CanTraverse())
            && (air || (naval ? state.Cells[i].Terrain.Sea : !state.Cells[i].Terrain.Sea || unit.Transport))
            && WorldUnitLayers.ValidTerrain(state, unit.Combatant.Profile, i)
            && WorldUnitLayers.HasSpace(state, unit.Combatant.Profile, unit.Owner, i, unit.Id)).ToArray();
        if (goals.Length == 0) return new(state.Revision, unit.Id, state.AiRandomState, state.AiRandomState, result);
        var distances = Movement.DistancesForAdvance(map, context.Cells, goals, context.Actor, rules.Movement.Search, unit.Cell, reachable.Keys.ToArray());
        if (distances.TryGetValue(unit.Cell, out long origin))
        {
            int destination = reachable.Keys.Where(i => i != unit.Cell && distances.TryGetValue(i, out long d) && d < origin
                && WorldUnitLayers.HasSpace(state, unit.Combatant.Profile, unit.Owner, i, unit.Id))
                .OrderBy(i => distances[i]).ThenBy(i => map.Distance(i, order.Center))
                .ThenBy(i => PositionTieKey(map, unit, i)).DefaultIfEmpty(-1).First();
            if (destination >= 0) result.Add(new(new(state.Revision, unit.Id, destination, order.Center, false), 1_000_000));
        }
        return new AiStrategyPlan(state.Revision, unit.Id, state.AiRandomState, state.AiRandomState, result)
        { ReadCells = goals.Append(order.Center).Distinct().OrderBy(cell => cell).ToArray(),
            ReadUnits = state.Units.Where(soldier => goals.Contains(soldier.Cell)).Select(soldier => soldier.Id).ToArray() };
    }

    public static WorldChange ExecuteStrategic(WorldState state, AiStrategyPlan plan, int selected, WorldAiRules rules)
    {
        WorldActions.Ready(state, plan.ExpectedRevision);
        rules.Validate();
        if (state.AiRandomState != plan.InitialRandomState) throw new RuleViolation("ai.strategy_stale_random", "AI random state changed after planning");
        if (selected < 0 || selected >= plan.Candidates.Count) throw new RuleViolation("ai.strategy_selection", "No such strategic candidate");
        var command = plan.Candidates[selected].Action;
        if (command.ExpectedRevision != plan.ExpectedRevision || command.UnitId != plan.UnitId)
            throw new RuleViolation("ai.strategy_selection", "Strategic command does not match its plan");
        var current = state;
        var notices = new List<WorldNotice>();
        if (command.BuyTransport)
        {
            if (rules.Strategy.Transport == null) throw new RuleViolation("ai.strategy_transport", "Transport policy is missing");
            var bought = WorldSupportActions.BuyTransport(current, current.Revision, command.UnitId, rules.Strategy.Transport);
            current = bought.State;
            notices.AddRange(bought.Notices);
        }
        var moved = WorldActions.Move(current, current.Revision, command.UnitId, command.Destination, rules.Movement);
        notices.AddRange(moved.Notices);
        notices.Add(new("ai.strategy_goal", command.UnitId, command.GoalCell));
        var next = PlanningScope.WithRevision(PlanningScope.WithAiRandomState(moved.State, plan.FinalRandomState), checked(state.Revision + 1));
        next.Validate();
        return new(next, notices) { Movements = moved.Movements };
    }
}
