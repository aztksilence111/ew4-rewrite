using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Ew4.Core;

internal enum AiUnitLayer { Front, Defend, Recover, Advance, Reserve }

// One controller per logical group, retained by the round owner. Layers contain
// tasks and unit assignments, not competing copies of complete unit plans.
internal sealed class GroupAiController : IDisposable
{
    internal sealed record MissionPlan(int[] Goals, Dictionary<string, int[]> Destinations,
        IReadOnlyDictionary<string, double>? Phases = null, IReadOnlyDictionary<string, long>? Counts = null, long Allocated = 0);
    private readonly record struct MemberInput(string Id, string Owner, int Cell);
    internal sealed class Mission
    {
        internal string Key { get; }
        internal AiUnitLayer Layer { get; }
        internal int Origin { get; set; }
        internal string Representative { get; set; }
        internal string[] Units { get; set; }
        internal string[] Owners { get; set; }
        internal GroupTaskScheduler.Job<MissionPlan>? Job;
        internal int[]? Goals;
        internal Dictionary<string, int[]>? Destinations;
        internal int WatchRadius;
        internal WorldAiRules Rules = null!;
        internal HashSet<int> ReadCells { get; } = new();
        internal EmptyGoalQuery? EmptyQuery;
        internal Mission(string key, AiUnitLayer layer, int origin, string representative, string[] units, string[] owners)
        { Key = key; Layer = layer; Origin = origin; Representative = representative; Units = units; Owners = owners; }
    }
    internal sealed record EmptyGoalQuery(int Origin, UnitProfile Profile, bool SourceAtSea,
        HashSet<string> Hostile, StrategicTargetIndex.Selection Selection);
    private sealed class Group
    {
        internal readonly string Id;
        internal string[] Members = Array.Empty<string>();
        internal Dictionary<string, Mission> Assignment = new(StringComparer.Ordinal);
        internal List<Mission> Missions = new();
        internal HashSet<string> ChangedUnits = new(StringComparer.Ordinal);
        internal bool Dirty = true;
        internal bool Started;
        internal Group(string id) { Id = id; }
    }
    private readonly Dictionary<string, Group> groups = new(StringComparer.Ordinal);
    private readonly int workers;
    private readonly bool reuseEmptyGoals;
    private GroupTaskScheduler? scheduler;
    private string? scenario, content;
    private int round;
    private const int RegionSide = 8, MaxGoals = 4;
    internal readonly record struct GoalInput(int Cell, long Score, string? Owner);
    internal static GoalInput[] PrepareGoalInputs(WorldState world, UnitState source, PlanningQueries queries,
        HashSet<string> hostile, StrategicTargetIndex? index, AiUnitLayer layer, HashSet<int> readCells, bool prune = true,
        StrategicTargetIndex.Selection? emptySelection = null)
    {
        var map = new HexMap(world.Width, world.Height);
        var best = new List<GoalInput>(MaxGoals);
        int[] candidates;
        using (RuleMetrics.Measure("ai.goals.candidateCells"))
            candidates = StrategicTargetIndex.GroupCandidateCells(world, source, queries, hostile, index, emptySelection).ToArray();
        bool air = WorldUnitLayers.Air(world, source), layered = WorldUnitLayers.Enabled(world);
        long occupiedBonus = layer == AiUnitLayer.Front ? 100000L : 1000L;
        long pruned = 0, checkedUnits = 0;
        using (RuleMetrics.Measure("ai.goals.rankCandidates"))
        foreach (int id in candidates)
        {
            var cell = world.Cells[id];
            if (!(air ? cell.Terrain.Active : cell.Terrain.CanTraverse())) continue;
            // Keep dependency coverage even when the current upper bound loses.
            readCells.Add(id);
            var all = queries.Occupants.GetValueOrDefault(id) ?? Array.Empty<UnitState>();
            long siteScore = (cell.Objective ? 8000L : 0) + (cell.BuildingKind != null ? 2000L : 0)
                - 12L * map.Distance(source.Cell, id);
            long upper = siteScore + (all.Length > 0 ? occupiedBonus : 100L);
            if (prune && best.Count == MaxGoals && (upper < best[^1].Score
                || upper == best[^1].Score && id > best[^1].Cell)) { pruned++; continue; }
            bool stationed = false, enemy = false;
            foreach (var unit in all)
            {
                checkedUnits++;
                if (layered && !WorldUnitLayers.CanAttack(world, source, unit)) continue;
                stationed = true;
                if (hostile.Contains(unit.Owner)) { enemy = true; break; }
            }
            if (air && !enemy || stationed && !enemy) continue;
            if (!enemy && (cell.Owner == null || !hostile.Contains(cell.Owner))) continue;
            var value = new GoalInput(id, siteScore + (stationed ? occupiedBonus : 100L), null);
            int slot = best.FindIndex(item => value.Score > item.Score || value.Score == item.Score && value.Cell < item.Cell);
            if (slot < 0) slot = best.Count;
            best.Insert(slot, value);
            if (best.Count > MaxGoals) best.RemoveAt(MaxGoals);
        }
        RuleMetrics.Count("ai.groups.goalCandidatesPruned", pruned);
        RuleMetrics.Count("ai.goals.candidatesVisited", candidates.Length);
        RuleMetrics.Count("ai.goals.targetUnitsChecked", checkedUnits);
        RuleMetrics.Count("ai.groups.goalInputsKept", best.Count);
        return best.ToArray();
    }
    // Mission inputs have one owner per cell. Keep only four entries per owner
    // (and four overall), with the original score/cell ordering and de-duplication.
    internal static (GoalInput[] All, Dictionary<string, GoalInput[]> Owners) SelectGoalInputs(IEnumerable<GoalInput> values,
        CancellationToken cancellation = default)
    {
        var all = new List<GoalInput>(MaxGoals);
        var owners = new Dictionary<string, List<GoalInput>>(StringComparer.Ordinal);
        static void Keep(List<GoalInput> best, GoalInput value)
        {
            for (int i = 0; i < best.Count; i++)
                if (best[i].Cell == value.Cell)
                {
                    if (best[i].Score >= value.Score) return;
                    best.RemoveAt(i); break;
                }
            int position = 0;
            while (position < best.Count && (best[position].Score > value.Score
                || best[position].Score == value.Score && best[position].Cell < value.Cell)) position++;
            if (position >= MaxGoals) return;
            best.Insert(position, value);
            if (best.Count > MaxGoals) best.RemoveAt(MaxGoals);
        }
        foreach (var value in values)
        {
            cancellation.ThrowIfCancellationRequested();
            Keep(all, value);
            if (value.Owner is not { } owner) continue;
            if (!owners.TryGetValue(owner, out var best)) owners.Add(owner, best = new(MaxGoals));
            Keep(best, value);
        }
        return (all.ToArray(), owners.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal));
    }
    internal static string Identity(FactionState faction) => faction.AiGroupId is { } id
        ? "group:" + id.Length + ":" + id : "faction:" + faction.Id.Length + ":" + faction.Id;
    internal static bool Autonomous(FactionState faction) => !faction.Human || faction.PlayerAi?.AutoBattle == true;
    internal GroupAiController(int workers = 2, bool reuseEmptyGoals = true)
    { this.workers = Math.Clamp(workers, 1, Math.Min(4, Environment.ProcessorCount)); this.reuseEmptyGoals = reuseEmptyGoals; }

    private void Reset(WorldState world)
    {
        if (scenario == world.ScenarioId && content == world.ContentRevision && round == world.Round) return;
        foreach (var group in groups.Values) Retire(group);
        groups.Clear(); scenario = world.ScenarioId; content = world.ContentRevision; round = world.Round;
    }
    private void Retire(Group group)
    {
        foreach (var mission in group.Missions) if (mission.Job != null) scheduler?.Cancel(mission.Job);
        group.Missions.Clear(); group.Assignment.Clear(); group.ChangedUnits.Clear(); group.Dirty = true;
    }
    private static string Domain(WorldState world, UnitState unit)
    {
        var profile = unit.Combatant.Profile;
        var policy = world.UnitLayers?.Profiles.GetValueOrDefault(profile.Id);
        // Profiles sharing this domain have equivalent layer targeting and
        // movement type; individual budgets and paths are applied at execution.
        string Encode(IEnumerable<string> values) => string.Concat(values.OrderBy(value => value, StringComparer.Ordinal)
            .Select(value => value.Length + ":" + value));
        return (WorldUnitLayers.Air(world, unit) ? "air:" : profile.Category == "naval" ? "sea:" : "land:")
            + unit.Transport + ":" + Encode(WorldUnitLayers.Occupies(world, profile))
            + ":" + Encode(policy?.AttackLayers ?? new[] { "surface" })
            + ":" + Encode(policy?.TargetCategories ?? Array.Empty<string>())
            + ":" + (WorldUnitLayers.Composite(world, profile) && world.Cells[unit.Cell].Terrain.Sea);
    }
    private static AiUnitLayer Classify(WorldState world, UnitState unit, WorldAiRules rules, PlanningQueries queries, HexMap map)
    {
        if (!rules.Behaviors.TryGetValue(unit.Behavior, out var behavior))
            throw new RuleViolation("ai.behavior", "Unmapped group unit AI behavior");
        if (rules.DefendOrders.ContainsKey(unit.Id)) return AiUnitLayer.Defend;
        if (unit.Combatant.ConstructionTurns > 0)
            return AiUnitLayer.Reserve;
        // This is a geometric task classification, never a complete route or
        // plan for an unrefreshed future country.
        int radius = checked(unit.Combatant.Profile.Movement + unit.Combatant.MaximumRange
            + (rules.Movement.Extensions?.PresetRangeCeiling ?? 0) + 2);
        bool enemy = queries.Nearby(map, unit.Cell, radius, true).Any(target =>
            WorldDiplomacy.Hostile(world, unit.Owner, target.Owner, rules.NeutralCamps)
            && WorldUnitLayers.CanAttack(world, unit, target));
        if (enemy) return AiUnitLayer.Front;
        if (!behavior.TacticalMove && !behavior.StrategicAdvance) return AiUnitLayer.Reserve;
        if (unit.ForceRecovery || (long)unit.Combatant.Health * 3 < unit.Combatant.MaximumHealth)
            return AiUnitLayer.Recover;
        return AiUnitLayer.Advance;
    }
    private Group Prepare(WorldState world, WorldAiRules rules, PlanningQueries queries, FactionState leader)
    {
        using var timing = RuleMetrics.Measure("ai.groups.prepare");
        Reset(world);
        string id = Identity(leader);
        if (!groups.TryGetValue(id, out var group)) groups.Add(id, group = new(id));
        if (!group.Dirty)
        {
            RefreshUnits(world, rules, queries, group);
            return group;
        }
        Retire(group);
        group.Members = world.Factions.Where(faction => Identity(faction) == id && Autonomous(faction) && !faction.Defeated)
            .Select(faction => faction.Id).ToArray();
        var members = group.Members.ToHashSet(StringComparer.Ordinal);
        var map = new HexMap(world.Width, world.Height);
        var units = (leader.AiGroupId is { } configured
            ? queries.AiGroupUnits.GetValueOrDefault(configured) ?? Array.Empty<UnitState>()
            : queries.OwnedUnits.GetValueOrDefault(leader.Id) ?? Array.Empty<UnitState>())
            .Where(unit => members.Contains(unit.Owner) && PlayerAi.GroupUnit(world, unit)).ToArray();
        var classified = units.Select(unit => (Unit: unit, Layer: Classify(world, unit, rules, queries, map), Domain: Domain(world, unit))).ToArray();
        foreach (var lane in classified.GroupBy(value => (value.Layer, X: value.Unit.Cell % world.Width / RegionSide,
            Y: value.Unit.Cell / world.Width / RegionSide, value.Domain)))
        {
            var ordered = lane.OrderBy(value => value.Unit.Cell).ThenBy(value => value.Unit.Id, StringComparer.Ordinal).ToArray();
            string key = id.Length + ":" + id + "/" + lane.Key.Layer + "/" + lane.Key.X + "/" + lane.Key.Y + "/" + lane.Key.Domain;
            var mission = new Mission(key, lane.Key.Layer, ordered[0].Unit.Cell, ordered[0].Unit.Id,
                ordered.Select(value => value.Unit.Id).ToArray(), ordered.Select(value => value.Unit.Owner).Distinct(StringComparer.Ordinal).ToArray()) { Rules = rules };
            mission.WatchRadius = ordered.Max(value => checked(value.Unit.Combatant.Profile.Movement
                + value.Unit.Combatant.MaximumRange + (rules.Movement.Extensions?.PresetRangeCeiling ?? 0) + RegionSide * 2 + 2));
            group.Missions.Add(mission);
            foreach (var unit in ordered) group.Assignment.Add(unit.Unit.Id, mission);
        }
        group.Dirty = false;
        RuleMetrics.Count("ai.groups.controllersPrepared");
        RuleMetrics.Count("ai.groups.membersPrepared", group.Members.Length);
        RuleMetrics.Count("ai.layers.unitsClassified", units.Length);
        RuleMetrics.Count("ai.layers.missionsPrepared", group.Missions.Count);
        return group;
    }
    private static string MissionKey(WorldState world, UnitState unit, string group, AiUnitLayer layer) =>
        group.Length + ":" + group + "/" + layer + "/" + unit.Cell % world.Width / RegionSide + "/"
        + unit.Cell / world.Width / RegionSide + "/" + Domain(world, unit);

    private void Invalidate(Mission mission)
    {
        if (mission.Job != null) scheduler?.Cancel(mission.Job);
        mission.Job = null; mission.Goals = null; mission.Destinations = null; mission.ReadCells.Clear();
    }
    private void RefreshUnits(WorldState world, WorldAiRules rules, PlanningQueries queries, Group group)
    {
        if (group.ChangedUnits.Count == 0) return;
        var members = group.Members.ToHashSet(StringComparer.Ordinal);
        var map = new HexMap(world.Width, world.Height);
        var affected = new HashSet<Mission>();
        foreach (string id in group.ChangedUnits.OrderBy(value => value, StringComparer.Ordinal))
        {
            UnitState? unit = queries.Units.GetValueOrDefault(id);
            bool included = unit != null && members.Contains(unit.Owner) && PlayerAi.GroupUnit(world, unit);
            var layer = included ? Classify(world, unit!, rules, queries, map) : AiUnitLayer.Reserve;
            string? key = included ? MissionKey(world, unit!, group.Id, layer) : null;
            if (group.Assignment.TryGetValue(id, out var previous))
            {
                if (previous.Key == key) { affected.Add(previous); continue; }
                previous.Units = previous.Units.Where(value => value != id).ToArray();
                previous.Destinations?.Remove(id); group.Assignment.Remove(id);
                if (previous.Units.Length == 0)
                { Invalidate(previous); group.Missions.Remove(previous); }
                else affected.Add(previous);
            }
            if (!included) continue;
            var mission = group.Missions.FirstOrDefault(value => value.Key == key);
            if (mission == null)
            {
                mission = new(key!, layer, unit!.Cell, id, new[] { id }, new[] { unit.Owner }) { Rules = rules };
                group.Missions.Add(mission);
            }
            else
            {
                mission.Units = mission.Units.Append(id).ToArray(); Invalidate(mission);
                if (!mission.Owners.Contains(unit!.Owner, StringComparer.Ordinal))
                { mission.Owners = mission.Owners.Append(unit.Owner).ToArray(); Invalidate(mission); }
            }
            mission.WatchRadius = Math.Max(mission.WatchRadius, checked(unit!.Combatant.Profile.Movement
                + unit.Combatant.MaximumRange + (rules.Movement.Extensions?.PresetRangeCeiling ?? 0) + RegionSide * 2 + 2));
            group.Assignment[id] = mission;
            affected.Add(mission);
        }
        foreach (var mission in affected)
        {
            if (mission.Units.Length == 0) continue;
            mission.Units = mission.Units.OrderBy(id => queries.Units[id].Cell).ThenBy(id => id, StringComparer.Ordinal).ToArray();
            mission.Representative = mission.Units[0]; mission.Origin = queries.Units[mission.Representative].Cell;
            mission.Owners = mission.Units.Select(id => queries.Units[id].Owner).Distinct(StringComparer.Ordinal).ToArray();
            Invalidate(mission);
        }
        RuleMetrics.Count("ai.layers.unitsReclassified", group.ChangedUnits.Count);
        group.ChangedUnits.Clear();
    }
    internal IReadOnlyList<(UnitState Unit, Mission Mission)> Ready(WorldState world, WorldAiRules rules,
        IReadOnlyCollection<string>? allowedUnits = null)
    {
        using var timing = RuleMetrics.Measure("ai.groups.ready");
        var queries = PlanningScope.Queries(world) ?? throw new InvalidOperationException("Group AI needs owned world queries");
        var faction = queries.Factions[world.ActiveFaction];
        var group = Prepare(world, rules, queries, faction);
        return (queries.OwnedUnits.GetValueOrDefault(faction.Id) ?? Array.Empty<UnitState>())
            .Where(unit => allowedUnits == null || allowedUnits.Contains(unit.Id))
            .Where(unit => PlayerAi.GroupUnit(world, unit))
            .Where(unit => rules.Behaviors.TryGetValue(unit.Behavior, out var behavior)
                && AiPlanning.Requests(behavior, new(unit.RemainingMovement, unit.Morale.Effective,
                    unit.Combatant.ConstructionTurns, unit.Acted)).Eligible)
            .Where(unit => group.Assignment.ContainsKey(unit.Id))
            .Select(unit => (Unit: unit, Mission: group.Assignment[unit.Id]))
            .OrderBy(value => value.Mission.Layer).ThenBy(value => value.Unit.Cell)
            .ThenBy(value => value.Unit.Id, StringComparer.Ordinal).ToArray();
    }
    internal (UnitState Unit, Mission Mission)? FutureTask(WorldState world, WorldAiRules rules, FactionState faction)
    {
        var queries = PlanningScope.Queries(world)!;
        var group = Prepare(world, rules, queries, faction);
        foreach (var unit in queries.OwnedUnits.GetValueOrDefault(faction.Id) ?? Array.Empty<UnitState>())
        {
            // Responsibility can be assigned before refresh. Actual action
            // eligibility is checked after the real start rule inside the lane.
            if (!PlayerAi.GroupUnit(world, unit) || unit.Combatant.Profile.Movement < 1
                || unit.Combatant.ConstructionTurns > 1 || !group.Assignment.TryGetValue(unit.Id, out var mission)
                || mission.Layer != AiUnitLayer.Advance) continue;
            return (unit, mission);
        }
        return null;
    }

    private void Enqueue(WorldState world, WorldAiRules rules, PlanningQueries queries, Mission mission)
    {
        using var timing = RuleMetrics.Measure("ai.groups.goalInputs");
        if (!queries.Units.TryGetValue(mission.Representative, out var source)) { mission.Goals = Array.Empty<int>(); return; }
        if (mission.Layer is AiUnitLayer.Reserve or AiUnitLayer.Defend) { mission.Goals = Array.Empty<int>(); return; }
        var map = new HexMap(world.Width, world.Height);
        var inputs = new List<GoalInput>();
        if (mission.Layer == AiUnitLayer.Recover)
        {
            using var recoveryTiming = RuleMetrics.Measure("ai.goals.recovery");
            foreach (string owner in mission.Owners)
                foreach (int cell in world.Cells is FrozenWorldCells recovery ? recovery.BuildingsOwnedBy(owner)
                    : queries.OwnedCells.GetValueOrDefault(owner) ?? Array.Empty<int>())
                    if (world.Cells[cell].Owner == owner && world.Cells[cell].BuildingKind != null && world.Cells[cell].Environment == 0)
                    {
                        inputs.Add(new(cell, 2000L - map.Distance(mission.Origin, cell), owner));
                        mission.ReadCells.Add(cell);
                    }
        }
        else
        {
            HashSet<string> hostile;
            using (RuleMetrics.Measure("ai.goals.hostility"))
            hostile = world.Factions.Where(faction => !faction.Defeated
                && mission.Owners.All(owner => WorldDiplomacy.Hostile(world, owner, faction.Id, rules.NeutralCamps)))
                .Select(faction => faction.Id).ToHashSet(StringComparer.Ordinal);
            var index = world.Cells is FrozenWorldCells frozen ? frozen.StrategicTargets(world.Width, world.Height) : null;
            StrategicTargetIndex.Selection? empty = null;
            using (RuleMetrics.Measure("ai.goals.emptyQuery"))
            {
            if (index != null && reuseEmptyGoals)
            {
                var cached = mission.EmptyQuery;
                bool atSea = world.Cells[source.Cell].Terrain.Sea;
                if (cached != null && cached.Origin == source.Cell && ReferenceEquals(cached.Profile, source.Combatant.Profile)
                    && cached.SourceAtSea == atSea && cached.Hostile.SetEquals(hostile))
                { empty = cached.Selection; RuleMetrics.Count("ai.groups.emptyInputsReused"); }
                else
                {
                    empty = index.Query(world, source, queries, hostile, emptyOnly: true);
                    mission.EmptyQuery = new(source.Cell, source.Combatant.Profile, atSea, hostile, empty);
                    RuleMetrics.Count("ai.groups.emptyInputsPrepared");
                }
            }
            }
            using (RuleMetrics.Measure("ai.goals.filterScore"))
            inputs.AddRange(PrepareGoalInputs(world, source, queries, hostile,
                index, mission.Layer, mission.ReadCells, emptySelection: empty));
        }
        GoalInput[] values;
        MemberInput[] members;
        using (RuleMetrics.Measure("ai.goals.packMembers"))
        {
        values = inputs.ToArray();
        members = mission.Units.Where(queries.Units.ContainsKey).Select(id => queries.Units[id])
            .Select(unit => new MemberInput(unit.Id, unit.Owner, unit.Cell)).ToArray();
        }
        int width = world.Width, height = world.Height;
        var access = new GroupTaskScheduler.Access();
        using (RuleMetrics.Measure("ai.goals.dependencies"))
        {
        access.Writes.Add("mission:" + mission.Key);
        access.ReadCells.UnionWith(mission.ReadCells);
        RuleMetrics.Count("ai.goals.numericDependencies", mission.ReadCells.Count);
        foreach (var member in members) { access.Reads.Add("unit:" + member.Id); access.Writes.Add("assignment:" + member.Id); }
        }
        scheduler ??= new GroupTaskScheduler(workers);
        bool diagnostics = RuleMetrics.Enabled;
        using (RuleMetrics.Measure("ai.goals.submit"))
        mission.Job = scheduler.Submit(access, cancellation =>
        {
            using var metrics = diagnostics ? RuleMetrics.Begin() : null;
            long allocated = diagnostics ? GC.GetAllocatedBytesForCurrentThread() : 0;
            MissionPlan plan;
            using (RuleMetrics.Measure("ai.layers.taskCompute"))
            {
            cancellation.ThrowIfCancellationRequested();
            var ranked = SelectGoalInputs(values, cancellation);
            var goals = ranked.All.Select(value => value.Cell).ToArray();
            var assignments = new Dictionary<string, int[]>(StringComparer.Ordinal);
            var loads = new Dictionary<int, int>();
            var geometry = new HexMap(width, height);
            foreach (var member in members)
            {
                cancellation.ThrowIfCancellationRequested();
                // Recovery facilities remain owned by the receiving unit.
                var candidates = ranked.Owners.Count == 0 ? ranked.All
                    : ranked.Owners.GetValueOrDefault(member.Owner) ?? Array.Empty<GoalInput>();
                var ordered = candidates.OrderBy(goal => geometry.Distance(member.Cell, goal.Cell)
                    + 4L * loads.GetValueOrDefault(goal.Cell)).ThenBy(goal => goal.Cell).Select(goal => goal.Cell).ToArray();
                assignments.Add(member.Id, ordered);
                if (ordered.Length > 0) loads[ordered[0]] = loads.GetValueOrDefault(ordered[0]) + 1;
            }
            plan = new MissionPlan(goals, assignments);
            }
            return plan with { Phases = metrics?.Snapshot(), Counts = metrics?.Counts(),
                Allocated = diagnostics ? GC.GetAllocatedBytesForCurrentThread() - allocated : 0 };
        });
        RuleMetrics.Count("ai.layers.goalTasksSubmitted");
        RuleMetrics.Count("ai.layers.goalFactsPrepared", values.Length);
    }
    internal IReadOnlyList<int> Goals(WorldState world, UnitState actor, Mission mission)
    {
        using var timing = RuleMetrics.Measure("ai.groups.goalsWait");
        if (mission.Goals == null)
        {
            // Preparing a layer or issuing an immediate strike does not need
            // goal inputs. Build only at this single actual consumption point.
            if (mission.Job == null) Enqueue(world, mission.Rules, PlanningScope.Queries(world)!, mission);
            if (mission.Job == null) return mission.Goals ?? Array.Empty<int>();
            var job = mission.Job;
            var plan = scheduler!.Take(job, RoundPlanningContext.CurrentCancellation);
            if (plan.Phases != null && plan.Counts != null) RuleMetrics.Merge(plan.Phases, plan.Counts);
            RuleMetrics.Count("ai.layers.workerAllocatedBytes", plan.Allocated);
            mission.Goals = plan.Goals; mission.Destinations = plan.Destinations;
            mission.Job = null;
            RuleMetrics.Count("ai.layers.goalTasksConsumed");
            RuleMetrics.Count("ai.layers.unitsAssigned", plan.Destinations.Count);
        }
        return mission.Destinations?.GetValueOrDefault(actor.Id) ?? Array.Empty<int>();
    }
    internal void Applied(WorldState before, WorldState after, WorldWriteJournal.Changes changes)
    {
        using var timing = RuleMetrics.Measure("ai.groups.applied");
        if (groups.Count == 0) return;
        foreach (var group in groups.Values)
            if (group.Members.Contains(before.ActiveFaction, StringComparer.Ordinal)) group.Started = true;
        if (!changes.Known || before.Round != after.Round || !CopiedConfigurationIdentity.Same(before.DiplomaticRelations, after.DiplomaticRelations)
            || !CopiedConfigurationIdentity.Same(before.UnitLayers, after.UnitLayers))
        { foreach (var group in groups.Values) Retire(group); return; }
        var nextFactions = after.Factions.ToDictionary(faction => faction.Id, StringComparer.Ordinal);
        bool membership = before.Factions.Count != after.Factions.Count || before.Factions.Any(faction =>
            !nextFactions.TryGetValue(faction.Id, out var next) || faction.AiGroupId != next.AiGroupId
            || faction.Human != next.Human || faction.PlayerAi?.AutoBattle != next.PlayerAi?.AutoBattle
            || !CopiedConfigurationIdentity.Same(faction.PlayerAi?.Tasks, next.PlayerAi?.Tasks)
            || faction.Defeated != next.Defeated || faction.Camp != next.Camp);
        if (membership) { foreach (var group in groups.Values) Retire(group); return; }
        var moved = changes.Units.Values.Where(change => change.Before.Cell != change.After.Cell
            || change.Before.Owner != change.After.Owner || change.Before.Transport != change.After.Transport
            || !ReferenceEquals(change.Before.Combatant.Profile, change.After.Combatant.Profile))
            .ToArray();
        var affectedCells = changes.Cells.Concat(moved.SelectMany(change => new[] { change.Before.Cell, change.After.Cell }))
            .Concat(changes.Added.Select(unit => unit.Cell)).ToHashSet();
        var map = new HexMap(after.Width, after.Height);
        foreach (var group in groups.Values)
        {
            // A new member changes assignment load; a new hostile unit enters
            // the global goal pool, including locations absent from ReadCells.
            var neutral = group.Missions.FirstOrDefault()?.Rules.NeutralCamps ?? Array.Empty<string>();
            if (changes.Added.Any(unit => group.Members.Contains(unit.Owner, StringComparer.Ordinal)
                || group.Members.Any(owner => WorldDiplomacy.Hostile(after, owner, unit.Owner, neutral))))
            { Retire(group); continue; }
            foreach (var change in changes.Units.Values)
                if ((group.Assignment.ContainsKey(change.Before.Id) || group.Members.Contains(change.After.Owner, StringComparer.Ordinal))
                    && (change.Before.Cell != change.After.Cell || change.Before.Owner != change.After.Owner
                        || change.Before.Behavior != change.After.Behavior || change.Before.ForceRecovery != change.After.ForceRecovery
                        || change.Before.Transport != change.After.Transport
                        || (change.Before.Combatant.ConstructionTurns == 0) != (change.After.Combatant.ConstructionTurns == 0)
                        || change.Before.Combatant.MaximumRange != change.After.Combatant.MaximumRange
                        || !ReferenceEquals(change.Before.Combatant.Profile, change.After.Combatant.Profile)
                        || ((long)change.Before.Combatant.Health * 3 < change.Before.Combatant.MaximumHealth)
                            != ((long)change.After.Combatant.Health * 3 < change.After.Combatant.MaximumHealth)))
                    group.ChangedUnits.Add(change.After.Id);
            foreach (var mission in group.Missions)
            {
                // Empty-ground selection depends on targetable occupancy only
                // on hostile land. Occupied/valuable goals and all dependency
                // cells are still rebuilt in their original order below.
                if (mission.EmptyQuery is { } cached &&
                    (changes.Cells.Any(cell => cached.Hostile.Contains(before.Cells[cell].Owner ?? "")
                        || cached.Hostile.Contains(after.Cells[cell].Owner ?? ""))
                    || moved.Any(change => cached.Hostile.Contains(before.Cells[change.Before.Cell].Owner ?? "")
                        || cached.Hostile.Contains(after.Cells[change.After.Cell].Owner ?? ""))
                    || changes.Added.Any(unit => cached.Hostile.Contains(after.Cells[unit.Cell].Owner ?? ""))))
                { mission.EmptyQuery = null; RuleMetrics.Count("ai.groups.emptyInputsInvalidated"); }
                bool nearbyForeignMove = moved.Any(change => !group.Assignment.ContainsKey(change.Before.Id)
                    && (map.Distance(mission.Origin, change.After.Cell) <= mission.WatchRadius
                        || map.Distance(mission.Origin, change.Before.Cell) <= mission.WatchRadius))
                    || changes.Added.Any(unit => !group.Members.Contains(unit.Owner, StringComparer.Ordinal)
                        && map.Distance(mission.Origin, unit.Cell) <= mission.WatchRadius);
                if (!mission.ReadCells.Overlaps(affectedCells) && !nearbyForeignMove) continue;
                if (mission.Job != null) scheduler?.Cancel(mission.Job);
                mission.Job = null; mission.Goals = null; mission.Destinations = null; mission.ReadCells.Clear();
                // A front/rear boundary changed: refresh this group's layer
                // membership before consuming another action.
                if (nearbyForeignMove) group.ChangedUnits.UnionWith(mission.Units);
            }
        }
    }
    public void Dispose()
    {
        foreach (var group in groups.Values) Retire(group);
        scheduler?.Dispose(); scheduler = null; groups.Clear();
    }
}
