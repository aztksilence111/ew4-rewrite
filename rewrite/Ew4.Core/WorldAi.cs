using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public abstract record WorldAiCommand(long ExpectedRevision, string UnitId);
public sealed record AiStrikeCommand(long ExpectedRevision, string UnitId, string TargetId) : WorldAiCommand(ExpectedRevision, UnitId);
public sealed record AiMoveCommand(long ExpectedRevision, string UnitId, int Destination, string? TargetId = null) : WorldAiCommand(ExpectedRevision, UnitId);
public sealed record AiHoldCommand(long ExpectedRevision, string UnitId) : WorldAiCommand(ExpectedRevision, UnitId);
public sealed record AiDefendOrder(int Center, int Radius);
public sealed record WorldAiRules
{
    public bool DisableHostileAiActiveSkills { get; init; }
    public IReadOnlyDictionary<string, AiDefendOrder> DefendOrders { get; init; } = new Dictionary<string, AiDefendOrder>();
    public AiTacticalRules Tactics { get; init; } = new();
    public IReadOnlyDictionary<string, int> ExperienceLevels { get; init; } = new Dictionary<string, int>();
    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> ProfileTraits { get; init; } = new Dictionary<string, IReadOnlyCollection<string>>();
    public IReadOnlyDictionary<int, int> SitePriorities { get; init; } = new Dictionary<int, int>();
    public IReadOnlyCollection<string> PriorityBehaviors { get; init; } = new[] { "1" };
    public IReadOnlyCollection<string> NeutralCamps { get; init; } = Array.Empty<string>();
    public WorldMoveRules Movement { get; init; } = new();
    public AiMoveScoringRules MoveScoring { get; init; } = new();
    public WorldStrategyRules Strategy { get; init; } = new();
    public AiHoldRules Hold { get; init; } = new();
    public string HoldInfantryCategory { get; init; } = "infantry";
    public IReadOnlyDictionary<string, AiBehavior> Behaviors { get; init; } = new Dictionary<string, AiBehavior>
    {
        ["default"] = new(true, true, true), ["0"] = new(true, true, true), ["1"] = new(false, true, true),
        ["2"] = new(true, true, true), ["3"] = new(true, false, false)
    };
    public bool UseOriginForMoveAttackScore { get; init; }
    public void Validate() => PlanningScope.Validate(this, ValidateCore);
    private void ValidateCore()
    {
        Tactics.Validate(); MoveScoring.Validate(); Strategy.Validate();
        if (DefendOrders.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value == null || p.Value.Center < 0 || p.Value.Radius is < 0 or > 6)
            || ExperienceLevels.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value < 0)
            || ProfileTraits.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value.Any(string.IsNullOrWhiteSpace))
            || SitePriorities.Any(p => p.Key < 0 || p.Value < 0) || PriorityBehaviors.Concat(NeutralCamps).Any(string.IsNullOrWhiteSpace)
            || string.IsNullOrWhiteSpace(HoldInfantryCategory) || Behaviors.Any(p => string.IsNullOrWhiteSpace(p.Key))
            || Hold.EnvironmentPenalty < 0 || Hold.NavalPenalty < 0 || Hold.InstallationMultiplier < 0)
            throw new RuleViolation("ai.configuration", "Invalid world AI mappings");
    }
}

public static partial class WorldAi
{
    internal static bool PureMoveQueries(WorldState state, UnitState unit, WorldAiRules rules) =>
        RoundPlanningContext.Current?.SharedNavigationReads.Dependencies.Enabled == true
        && PlanningScope.CanQuery(rules.Movement) && PlanningScope.CanQueryWorld(state)
        && PlanningScope.CanReuseMovementRange(rules.Movement, unit.Combatant) && ScenarioRules.NoDueCandidateEvents(state)
        && (rules.Movement.Extensions == null || !(RoundPlanningContext.Current?.Bound(rules.Movement.Extensions, unit.Combatant)
            ?? rules.Movement.Extensions.Bound(unit.Combatant).ToArray()).Any(binding => binding.Skill.Kind == "passive"
                && binding.Skill.Effects.Any(effect => effect.Event is "unit.move_end" or "unit.captured")));
    private static AiUnitFacts Facts(WorldState state, UnitState value, WorldAiRules rules)
    {
        var cache = PlanningScope.Queries(state)?.Ai(rules);
        if (cache != null && cache.TryUnit(value, out var found))
        { RuleMetrics.Count("ai.roundJob.sharedUnitFactsHits"); return found; }
        var facts = BuildFacts(state, value, rules);
        cache?.Remember(value, facts);
        return facts;
    }
    private static AiUnitFacts BuildFacts(WorldState state, UnitState value, WorldAiRules rules)
    {
        if (!rules.ExperienceLevels.TryGetValue(value.Veterancy, out int level)) throw new RuleViolation("ai.stage", "Unmapped veterancy level");
        var profile = value.Combatant.Profile;
        return new()
        {
            Category = profile.Category, Types = profile.TypeRules == null ? Array.Empty<string>() : UnitTypes.Ids(profile).ToArray(), Grade = profile.Grade, Health = value.Combatant.Health, MaximumHealth = value.Combatant.MaximumHealth,
            ExperienceLevel = level, AtSea = !WorldUnitLayers.Air(state, value) && state.Cells[value.Cell].Terrain.Sea, HasCommander = value.CommanderId != null,
            Transport = value.Transport, UnderConstruction = value.Combatant.ConstructionTurns > 0, PriorityCommander = rules.PriorityBehaviors.Contains(value.Behavior),
            Traits = profile.Traits.Concat(rules.ProfileTraits.TryGetValue(profile.Id, out var traits) ? traits : Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray()
        };
    }

    private static AiSiteFacts Site(WorldState state, int index, WorldAiRules rules)
    {
        var cache = PlanningScope.Queries(state)?.Ai(rules);
        if (cache != null && cache.TrySite(index, out var found))
        { RuleMetrics.Count("ai.roundJob.sharedSiteFactsHits"); return found; }
        var site = state.Cells[index];
        var facts = new AiSiteFacts(site.BuildingKind, site.BuildingLevel, site.InstallationKind,
            rules.SitePriorities.TryGetValue(index, out int priority) ? priority : site.Objective ? 1 : 0,
            site.Owner != null && state.Factions.Single(f => f.Id == site.Owner).Human);
        cache?.Remember(index, facts);
        return facts;
    }
    internal static void PrimeCandidateReadFacts(WorldState state, UnitState unit, WorldAiRules rules)
    {
        _ = Facts(state, unit, rules);
        _ = Site(state, unit.Cell, rules);
        var reachable = WorldActions.MovementRange(state, unit, rules.Movement);
        foreach (int cell in reachable.Keys) _ = Site(state, cell, rules);
        RuleMetrics.Count("ai.roundJob.candidateFactsPrimed", reachable.Count + 1);
    }

    private static long ThreatStrength(WorldState state, UnitState unit, WorldAiRules rules)
    {
        var map = new HexMap(state.Width, state.Height);
        var queries = PlanningScope.Queries(state);
        var factions = queries?.Factions ?? state.Factions.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var faction = factions[unit.Owner];
        long threat = 0;
        var nearby = queries != null && (long)rules.Strategy.ThreatRadius * rules.Strategy.ThreatRadius < state.Units.Count
            ? map.Within(unit.Cell, rules.Strategy.ThreatRadius).SelectMany(cell => queries.Occupants.GetValueOrDefault(cell) ?? [])
            : state.Units;
        foreach (var enemy in nearby)
        {
            var owner = factions[enemy.Owner];
            if (!WorldDiplomacy.Hostile(state, faction.Id, owner.Id, rules.NeutralCamps) || owner.Defeated) continue;
            int distance = map.Distance(unit.Cell, enemy.Cell);
            if (distance > 0 && distance <= rules.Strategy.ThreatRadius)
                threat = checked(threat + AiTactics.Strength(Facts(state, enemy, rules), rules.Tactics) / distance);
        }
        return threat;
    }

    public static IReadOnlyList<AiCandidate<AiStrikeCommand>> StrikeCandidates(WorldState state, string unitId, WorldAiRules rules)
        => StrikeCandidates(state, unitId, rules, null);

    private static IReadOnlyList<AiCandidate<AiStrikeCommand>> StrikeCandidates(WorldState state, string unitId, WorldAiRules rules,
        IReadOnlyCollection<int>? taskCells)
    {
        var active = WorldActions.Ready(state, state.Revision);
        rules.Validate();
        var unit = RoundPlanningContext.Current != null && PlanningScope.Queries(state) is { } queries
            ? queries.Units.GetValueOrDefault(unitId) : state.Units.SingleOrDefault(u => u.Id == unitId);
        if (unit == null || unit.Owner != active.Id) throw new RuleViolation("ai.unit", "Unknown active faction unit");
        var map = new HexMap(state.Width, state.Height);
        var factions = PlanningScope.Queries(state)?.Factions ?? state.Factions.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var result = new List<AiCandidate<AiStrikeCommand>>();
        var attacker = Facts(state, unit, rules);
        int maximumRange = CommandOrders.MaximumRange(state, unit, rules.Movement.Extensions);
        // Rear-area movement projections often have no hostile unit in range.
        // Keep source validation, attacker facts and scripted range queries,
        // then avoid constructing a spatial/unit-order index for that ephemeral
        // projection. Inspect the projected world so spawned units/diplomacy
        // changes from movement events are included.
        bool hostileInRange = RoundPlanningContext.Current != null && PlanningScope.Queries(state) is { } spatial
            ? spatial.HasHostileInRange(map, unit.Cell, maximumRange, rules)
            : state.Units.Any(target => map.Distance(unit.Cell, target.Cell) <= maximumRange
                && WorldDiplomacy.Hostile(state, active.Id, target.Owner, rules.NeutralCamps));
        if (!hostileInRange)
        {
            RuleMetrics.Count("ai.strike.rearQuickExit");
            return result;
        }
        var targets = PlanningScope.Queries(state)?.Nearby(map, unit.Cell, maximumRange, true) ?? state.Units;
        foreach (var target in targets)
        {
            if (taskCells != null && !taskCells.Contains(target.Cell)) continue;
            var owner = factions[target.Owner];
            if (!WorldDiplomacy.Hostile(state, active.Id, owner.Id, rules.NeutralCamps) || !WorldUnitLayers.CanAttack(state, unit, target)) continue;
            if (AttackLegality.Check(true, true, unit.Combatant.ConstructionTurns, unit.Acted, unit.Morale.Effective,
                map.Distance(unit.Cell, target.Cell), unit.Combatant.Profile.MinimumRange, maximumRange) != AttackBlock.None) continue;
            long score = AiTactics.AttackScore(attacker, Facts(state, target, rules), Site(state, unit.Cell, rules), Site(state, target.Cell, rules), false, rules.Tactics);
            score = SkillPresets.TargetScore(target.Combatant, score, rules.Movement.Extensions);
            result.Add(new(new(state.Revision, unit.Id, target.Id), AiTactics.StrikeScore(score, attacker, rules.Tactics)));
        }
        return result;
    }

    public static WorldChange ExecuteStrike(WorldState state, AiStrikeCommand command, WorldBattleRules battleRules) =>
        WorldBattle.Attack(state, command.ExpectedRevision, command.UnitId, command.TargetId, battleRules);

    public static IReadOnlyList<AiCandidate<AiMoveCommand>> TacticalMoveCandidates(WorldState state, string unitId, WorldAiRules rules)
    {
        using var planning = PlanningScope.Begin(rules);
        using var conditions = rules.Movement.Extensions?.Scripts?.BeginScenarioConditionBatch();
        return TacticalMoveSequence(state, unitId, rules).Where(c => c != null).Select(c => c!).ToArray();
    }

    // The caller opens query/interpreter scopes around each MoveNext. No lease
    // or ThreadStatic scope survives a yield or a request boundary.
    internal static IEnumerable<AiCandidate<AiMoveCommand>?> TacticalMoveSequence(WorldState state, string unitId, WorldAiRules rules,
        IReadOnlyCollection<int>? taskCells = null)
    {
        var faction = WorldActions.Ready(state, state.Revision);
        rules.Validate();
        // Freeze the common candidate base once; each alternative subsequently
        // owns only changed pages. Detached-table adapters cannot observe CLR identity.
        bool needsSnapshot = !PlanningScope.CanTrust(rules.Movement) && PlanningScope.FrozenSnapshots
            && PlanningScope.CanQuery(rules.Movement) && PlanningScope.CanQueryWorld(state);
        WorldActions.MoveCandidateSnapshot? snapshot = null;
        var unit = state.Units.SingleOrDefault(u => u.Id == unitId);
        if (unit == null || unit.Owner != faction.Id) throw new RuleViolation("ai.unit", "Unknown active faction unit");
        if (WorldDiplomacy.Dormant(state, faction.Id, rules.NeutralCamps)) yield break;
        if (unit.RemainingMovement < 1 || unit.Morale.Effective == -3) yield break;
        var originalFacts = Facts(state, unit, rules);
        long sourceValue = AiTactics.Location(Site(state, unit.Cell, rules), originalFacts, rules.Tactics);
        AiCandidate<AiMoveCommand>? move = null, combo = null;
        IReadOnlyDictionary<int, ReachableCell> range;
        using (RuleMetrics.Measure("ai.layers.tacticalRange")) range = WorldActions.MovementRange(state, unit, rules.Movement);
        var queries = PlanningScope.Queries(state);
        var occupied = queries?.Occupants;
        rules.DefendOrders.TryGetValue(unit.Id, out var defend);
        var map = new HexMap(state.Width, state.Height);
        var taskUnits = queries != null && taskCells != null ? queries.AtCells(taskCells).ToArray() : null;
        var targetUnits = (IEnumerable<UnitState>?)taskUnits ?? state.Units;
        if (taskUnits != null) RuleMetrics.Count("ai.layers.tacticalUnitVisitsAvoided", state.Units.Count - taskUnits.Length);
        var fronts = targetUnits.Where(u => (taskCells == null || taskUnits != null || taskCells.Contains(u.Cell))
            && WorldDiplomacy.Hostile(state, faction.Id, u.Owner, rules.NeutralCamps)
            && WorldUnitLayers.CanAttack(state, unit, u)).Select(u => u.Cell).Distinct().ToArray();
        // The pure movement score uses only pre-move facts. A private projection
        // is needed solely for the optional move+strike candidate. Keep unknown
        // adapters, due scenario events and movement effects on the full path.
        bool omitRearProjection = PureMoveQueries(state, unit, rules);
        int possibleRange = omitRearProjection ? checked(unit.Combatant.MaximumRange + (rules.Movement.Extensions?.PresetRangeCeiling ?? 0)) : 0;
        // AI movement cannot provoke an allied faction (that reaction is a
        // human-captor rule). Keep neutral troops because a later hostility
        // change must not turn a previously excluded nearby unit into a target.
        var potentialTargets = omitRearProjection ? targetUnits.Where(other => other.Id != unit.Id
            && (taskCells == null || taskUnits != null || taskCells.Contains(other.Cell))
            && (faction.Human || !WorldDiplomacy.Allied(state, faction.Id, other.Owner)) && WorldUnitLayers.CanAttack(state, unit, other)).ToArray() : [];
        var rearTargets = potentialTargets.Select(other => other.Cell).Distinct().ToArray();
        long localTargetArea = Math.Min(map.Count, 6L * possibleRange * (possibleRange + 1L) + 1L);
        bool rearUsesSpatialIndex = rearTargets.Length > localTargetArea;
        bool scoringUsesSpatialIndex = potentialTargets.Length > localTargetArea;
        var rearTargetSet = rearUsesSpatialIndex ? rearTargets.ToHashSet() : null;
        Dictionary<int, UnitState[]>? targetsByCell = scoringUsesSpatialIndex
            ? potentialTargets.GroupBy(other => other.Cell).ToDictionary(group => group.Key, group => group.ToArray()) : null;
        bool Rear(int cell)
        {
            if (!rearUsesSpatialIndex) return !rearTargets.Any(other => map.Distance(cell, other) <= possibleRange);
            foreach (int nearby in map.Within(cell, possibleRange, true))
                if (rearTargetSet!.Contains(nearby)) return false;
            return true;
        }
        var attackBounds = new Dictionary<string, (long Attack, long Priority)>(StringComparer.Ordinal);
        long healthUpper = Math.Max(0, Math.Max(rules.Tactics.HealthyAttackerBonus, Math.Max(rules.Tactics.OverHalfHealthBonus,
            Math.Max(rules.Tactics.UnderHalfHealthBonus, rules.Tactics.FullHealthUnderHalfBonus))));
        void ScoreTarget(UnitState target, AiMoveFacts moveFacts, ref long best)
        {
            if (!attackBounds.TryGetValue(target.Id, out var bounds))
            {
                var defender = Facts(state, target, rules); var site = Site(state, target.Cell, rules);
                long bound = checked(((long)originalFacts.ExperienceLevel - defender.ExperienceLevel) * rules.Tactics.ExperienceDifferenceBonus
                    + AiTactics.Location(site, defender, rules.Tactics));
                bound = checked(bound + healthUpper);
                foreach (var modifier in rules.Tactics.Modifiers)
                    bound = checked(bound + Math.Max(0, checked(modifier.Bonus + modifier.PerBuildingLevel * site.BuildingLevel)));
                attackBounds.Add(target.Id, bounds = (bound, SkillPresets.TargetScore(target.Combatant, 0, rules.Movement.Extensions)));
            }
            long candidate = checked(AiMovement.MoveAttackScore(moveFacts, bounds.Attack, unit.Combatant.Health, unit.Combatant.MaximumHealth, rules.MoveScoring)
                + bounds.Priority);
            best = Math.Max(best, candidate);
        }
        long UpperBound(int cell, AiMoveFacts moveFacts)
        {
            if (unit.Acted || unit.Combatant.ConstructionTurns > 0) return long.MinValue;
            long best = long.MinValue;
            if (scoringUsesSpatialIndex)
            {
                int visited = 0;
                foreach (int nearby in map.Within(cell, possibleRange, true))
                {
                    visited++;
                    if (targetsByCell!.TryGetValue(nearby, out var units))
                        foreach (var target in units) ScoreTarget(target, moveFacts, ref best);
                }
                RuleMetrics.Count("ai.layers.targetSpatialCellsVisited", visited);
            }
            else foreach (var target in potentialTargets)
            {
                if (map.Distance(cell, target.Cell) <= possibleRange) ScoreTarget(target, moveFacts, ref best);
            }
            return best;
        }
        var frontDistances = new Dictionary<int, int>();
        var taskGoals = taskCells is { Count: > 0 } ? taskCells.ToArray() : null;
        var taskOriginDistances = taskGoals?.Select(goal => map.Distance(unit.Cell, goal)).ToArray();
        int FrontDistance(int cell)
        {
            if (fronts.Length == 0) return 0;
            if (!frontDistances.TryGetValue(cell, out int distance))
                frontDistances.Add(cell, distance = fronts.Min(front => map.Distance(cell, front)));
            return distance;
        }
        bool BetterPosition(int cell, int previous)
        {
            int distance = FrontDistance(cell), oldDistance = FrontDistance(previous);
            return distance < oldDistance || distance == oldDistance && (range[cell].Remaining > range[previous].Remaining
                || range[cell].Remaining == range[previous].Remaining && PositionTieKey(map, unit, cell) < PositionTieKey(map, unit, previous));
        }
        if (defend != null && defend.Center >= map!.Count)
            throw new RuleViolation("ai.defend_center", "AI defense center is outside the map");
        // Equal tactical gains favor the front and conserve movement. Geometric
        // ties use a stable unit-specific key, never ascending map identifiers.
        foreach (int cellId in range.Keys.OrderBy(i => i))
        {
            // A collective task narrows local materialization before any
            // projection or combat scoring is produced.
            if (taskGoals != null)
            {
                bool taskRelevant = false;
                for (int i = 0; i < taskGoals.Length; i++)
                {
                    int distance = map.Distance(cellId, taskGoals[i]);
                    if (distance < taskOriginDistances![i] || distance <= unit.Combatant.MaximumRange)
                    { taskRelevant = true; break; }
                }
                if (!taskRelevant) continue;
            }
            if (defend != null && map!.Distance(cellId, defend.Center) > defend.Radius) continue;
            if (cellId == unit.Cell || (WorldUnitLayers.Enabled(state)
                ? !WorldUnitLayers.HasSpace(state, unit.Combatant.Profile, unit.Owner, cellId, unit.Id)
                : (occupied != null ? occupied.ContainsKey(cellId) : state.Units.Any(u => u.Cell == cellId)))) continue;
            var site = state.Cells[cellId];
            var owner = site.Owner == null ? null : state.Factions.Single(f => f.Id == site.Owner);
            var relation = owner?.Id == faction.Id ? AiTerritoryRelation.Owned : owner != null && WorldDiplomacy.Allied(state, owner.Id, faction.Id) ? AiTerritoryRelation.Allied
                : owner == null || !WorldDiplomacy.Hostile(state, faction.Id, owner.Id, rules.NeutralCamps) ? AiTerritoryRelation.NonAllied : AiTerritoryRelation.Hostile;
            var facts = new AiMoveFacts(sourceValue, AiTactics.Location(Site(state, cellId, rules), null, rules.Tactics), relation,
                site.Environment, site.BuildingKind == null ? 0 : site.BuildingLevel, unit.Combatant.Health < unit.Combatant.MaximumHealth, owner?.Human == true);
            long score = AiMovement.MoveScore(facts, rules.MoveScoring);
            // An empty sea endpoint is released when the ship leaves. Coloring
            // another patch of water is not a lasting capture or tactical gain.
            if (rules.Movement.Territory.ReleaseEmptySea && site.Terrain.Sea && site.BuildingKind == null && site.InstallationKind == null) score = 0;
            if (score > 0 && (move == null || score > move.Score || score == move.Score && BetterPosition(cellId, move.Action.Destination)))
                move = new(new(state.Revision, unit.Id, cellId), score);
            if (omitRearProjection && Rear(cellId))
            { RuleMetrics.Count("ai.dependencies.rearProjectionOmitted"); yield return null; continue; }
            if (omitRearProjection)
            {
                long upper;
                try { upper = UpperBound(cellId, facts); }
                catch (OverflowException) { upper = long.MaxValue; }
                if (upper != long.MaxValue && (upper <= 0 || combo != null && (upper < combo.Score
                    || upper == combo.Score && !BetterPosition(cellId, combo.Action.Destination))))
                { RuleMetrics.Count("ai.candidates.boundProjectionOmitted"); yield return null; continue; }
            }
            WorldState projected;
            using (RuleMetrics.Measure("ai.layers.moveProjection"))
            {
                if (needsSnapshot) snapshot ??= new WorldActions.MoveCandidateSnapshot(state, rules.Movement);
                projected = (snapshot == null ? WorldActions.ProjectMove(state, unit.Id, cellId, rules.Movement, range)
                    : snapshot.Project(unit.Id, cellId, rules.Movement, range)).State;
            }
            if (projected.Phase == TurnPhase.Finished || projected.PendingDialogue != null) { yield return null; continue; }
            using (RuleMetrics.Measure("ai.layers.moveStrike"))
            foreach (var target in StrikeCandidates(projected, unit.Id, rules, taskCells))
            {
                var targetUnit = projected.Units.Single(u => u.Id == target.Action.TargetId);
                var scoreState = rules.UseOriginForMoveAttackScore ? state : projected;
                var scoreUnit = scoreState.Units.Single(u => u.Id == unit.Id);
                long attackScore = AiTactics.AttackScore(Facts(scoreState, scoreUnit, rules), Facts(projected, targetUnit, rules),
                    Site(scoreState, scoreUnit.Cell, rules), Site(projected, targetUnit.Cell, rules), false, rules.Tactics);
                long combined = AiMovement.MoveAttackScore(facts, attackScore, unit.Combatant.Health, unit.Combatant.MaximumHealth, rules.MoveScoring);
                combined = SkillPresets.TargetScore(targetUnit.Combatant, combined, rules.Movement.Extensions);
                if (combined > 0 && (combo == null || combined > combo.Score || combined == combo.Score && BetterPosition(cellId, combo.Action.Destination)))
                    combo = new(new(state.Revision, unit.Id, cellId, targetUnit.Id), combined);
            }
            yield return null;
        }
        if (move != null) yield return move;
        if (combo != null) yield return combo;
    }

    public static WorldChange ExecuteMove(WorldState state, AiMoveCommand command, WorldAiRules rules, WorldBattleRules battleRules)
    {
        using var attribution = RuleMetrics.Attribute("move");
        rules.Validate();
        var moved = WorldActions.Move(state, command.ExpectedRevision, command.UnitId, command.Destination, rules.Movement);
        if (command.TargetId == null || moved.State.Phase == TurnPhase.Finished || moved.State.PendingDialogue != null) return moved;
        var attacked = WorldBattle.Attack(moved.State, moved.State.Revision, command.UnitId, command.TargetId, battleRules);
        var next = PlanningScope.WithRevision(attacked.State, checked(state.Revision + 1));
        next.Validate();
        return new(next, moved.Notices.Concat(attacked.Notices).ToArray()) { Movements = moved.Movements,
            ScenarioCheckedState = ReferenceEquals(attacked.ScenarioCheckedState, attacked.State) ? next : null };
    }
}
