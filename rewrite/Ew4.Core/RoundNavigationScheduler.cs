using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Ew4.Core;

// Single-flight, pure movement queries. The coordinator owns keys and results;
// workers receive immutable scalar-only cost maps and never invoke rules/Lua/RNG.
internal sealed class RoundNavigationScheduler : IDisposable
{
    private sealed record Map(int Id, MovementCell[] Cells, int Hash);
    private sealed record OccupancyPatch(WeakReference<MovementCell[]> Source, int[] Cells);
    private static readonly ConditionalWeakTable<MovementCell[], OccupancyPatch> occupancyPatches = new();

    // Only PlanningQueries' certified, immutable occupancy updates enter here.
    // A weak parent avoids retaining the history of every movement map.
    internal static void RecordOccupancyPatch(MovementCell[] source, MovementCell[] result, IReadOnlyCollection<int> changed)
        => occupancyPatches.Add(result, new(new(source), changed.ToArray()));

    private static MovementCell Normalize(MovementCell cell, string camp)
    {
        string? occupied = cell.OccupantCamp == null || cell.OccupantCamp == camp ? null : "blocked";
        return cell.OccupantCamp == occupied ? cell : cell with { OccupantCamp = occupied };
    }
    private static int CellHash(int index, MovementCell cell) => HashCode.Combine(index, cell);
    private sealed record Key(int Map, int Width, int Height, int Origin, MovementActor Actor, MovementRules Rules);
    private sealed record Outcome(IReadOnlyDictionary<int, ReachableCell> Range,
        IReadOnlyDictionary<string, double>? Phases, IReadOnlyDictionary<string, long>? Counts);
    private sealed class Work(Task<Outcome> task)
    {
        internal Task<Outcome> Task { get; } = task;
        internal bool MetricsConsumed;
        internal int Consumers;
    }
    private readonly Dictionary<int, List<Map>> maps = new();
    private readonly Queue<(int Hash, Map Map)> mapOrder = new();
    private readonly ConditionalWeakTable<MovementCell[], Dictionary<string, Map>> sourceMaps = new();
    private readonly Dictionary<Key, Work> work = new();
    private readonly Queue<Key> workOrder = new();
    private readonly Dictionary<Key, int[]> components = new();
    private readonly Queue<Key> componentOrder = new();
    private sealed record GoalKey(Key Movement, string Goals, string Landings);
    private sealed record GoalWork(Movement.AdvanceSearch Search, long Limit);
    private readonly Dictionary<GoalKey, GoalWork> advances = new();
    private readonly Queue<GoalKey> advanceOrder = new();
    private Key? advanceActor;
    private long actorSearchCells;
    private readonly Dictionary<(GoalKey Key, long Limit), IReadOnlyDictionary<int, long>> completedAdvances = new();
    private readonly SemaphoreSlim slots;
    private readonly CancellationTokenSource cancellation = new();
    private readonly bool diagnostics = RuleMetrics.Enabled;
    private readonly int workers;
    private readonly NavigationDependencies dependencies;
    private int mapSequence;
    private string? primedFaction;
    private int primedRound;
    private static void Retire(Work entry)
    {
        try
        {
            var result = entry.Task.GetAwaiter().GetResult(); Merge(entry, result);
            if (entry.Consumers == 0) RuleMetrics.Count("ai.roundNavigation.unused");
        }
        catch (OperationCanceledException) { RuleMetrics.Count("ai.roundNavigation.cancelled"); }
    }

    internal RoundNavigationScheduler(int workers = 2, NavigationDependencies? dependencies = null)
    {
        this.workers = Math.Max(1, Math.Min(workers, Environment.ProcessorCount)); slots = new(this.workers);
        this.dependencies = dependencies ?? new();
    }

    private Map Canonical(MovementCell[] cells, string camp)
    {
        var known = sourceMaps.GetOrCreateValue(cells);
        if (known.TryGetValue(camp, out var cached)) return cached;
        MovementCell[]? normalized = null;
        int hash = 17;
        if (occupancyPatches.TryGetValue(cells, out var patch) && patch.Source.TryGetTarget(out var source)
            && sourceMaps.TryGetValue(source, out var parents) && parents.TryGetValue(camp, out var parent))
        {
            hash = parent.Hash;
            foreach (int index in patch.Cells)
            {
                var cell = Normalize(cells[index], camp);
                var previous = parent.Cells[index];
                if (cell == previous) continue;
                normalized ??= (MovementCell[])parent.Cells.Clone();
                normalized[index] = cell;
                hash ^= CellHash(index, previous) ^ CellHash(index, cell);
            }
            RuleMetrics.Count("ai.roundNavigation.normalizedPatchCells", patch.Cells.Length);
            RuleMetrics.Count("ai.roundNavigation.normalizedCellVisitsAvoided", cells.Length - patch.Cells.Length);
            if (normalized == null)
            {
                known[camp] = parent;
                RuleMetrics.Count("ai.roundNavigation.normalizedMapUnchanged");
                return parent;
            }
        }
        else
        {
            normalized = new MovementCell[cells.Length];
            for (int index = 0; index < cells.Length; index++)
            {
                normalized[index] = Normalize(cells[index], camp);
                hash ^= CellHash(index, normalized[index]);
            }
            RuleMetrics.Count("ai.roundNavigation.normalizedFullCells", cells.Length);
        }
        if (!maps.TryGetValue(hash, out var alternatives)) maps.Add(hash, alternatives = new());
        foreach (var alternative in alternatives)
            if (alternative.Cells.SequenceEqual(normalized))
            {
                known[camp] = alternative;
                RuleMetrics.Count("ai.roundNavigation.mapReused");
                return alternative;
            }
        var result = new Map(++mapSequence, normalized, hash);
        alternatives.Add(result); known[camp] = result;
        mapOrder.Enqueue((hash, result));
        if (mapOrder.Count > 64)
        {
            var oldest = mapOrder.Dequeue();
            var bucket = maps[oldest.Hash]; bucket.Remove(oldest.Map);
            if (bucket.Count == 0) maps.Remove(oldest.Hash);
            RuleMetrics.Count("ai.roundNavigation.mapEvictions");
        }
        RuleMetrics.Count("ai.roundNavigation.maps");
        return result;
    }

    private Work Schedule(HexMap map, MovementCell[] cells, int origin, MovementActor actor, MovementRules rules)
    {
        var normalized = Canonical(cells, actor.Camp);
        var normalizedActor = actor with { Camp = "self" };
        var key = new Key(normalized.Id, map.Width, map.Height, origin, normalizedActor, rules);
        if (work.TryGetValue(key, out var existing))
        { RuleMetrics.Count("ai.roundNavigation.sameKeyJoined"); return existing; }
        Outcome Compute()
        {
            using var metrics = diagnostics ? RuleMetrics.Begin() : null;
            long allocated = diagnostics ? GC.GetAllocatedBytesForCurrentThread() : 0;
            IReadOnlyDictionary<int, ReachableCell> range;
            if (!dependencies.TryRange(map, normalized.Cells, origin, normalizedActor, rules, out range))
            {
                var reads = dependencies.Enabled ? new NavigationDependencies.Reads(normalized.Cells) : null;
                range = Movement.Reachable(map, (IReadOnlyList<MovementCell>?)reads ?? normalized.Cells, origin, normalizedActor, rules);
                if (reads != null) dependencies.StoreRange(map, origin, normalizedActor, rules, reads.Seal(), range);
                RuleMetrics.Count("ai.roundNavigation.solved");
            }
            if (diagnostics) RuleMetrics.Count("ai.roundNavigation.workerAllocatedBytes", GC.GetAllocatedBytesForCurrentThread() - allocated);
            return new(range, metrics?.Snapshot(), metrics?.Counts());
        }
        Task<Outcome> task;
        if (workers == 1) task = Task.FromResult(Compute());
        else task = Task.Run(() =>
        {
            slots.Wait(cancellation.Token);
            try { return Compute(); }
            finally { slots.Release(); }
        }, cancellation.Token);
        var scheduled = new Work(task); work.Add(key, scheduled);
        workOrder.Enqueue(key);
        while (work.Count > 128)
        {
            var oldest = workOrder.Dequeue();
            var entry = work[oldest];
            Retire(entry); work.Remove(oldest);
            RuleMetrics.Count("ai.roundNavigation.retired");
        }
        RuleMetrics.Count("ai.roundNavigation.scheduled");
        return scheduled;
    }
    private static void Merge(Work entry, Outcome outcome)
    {
        if (entry.MetricsConsumed) return;
        if (outcome.Phases != null && outcome.Counts != null) RuleMetrics.Merge(outcome.Phases, outcome.Counts);
        entry.MetricsConsumed = true;
    }
    internal IReadOnlyDictionary<int, ReachableCell> Reachable(HexMap map, MovementCell[] cells,
        int origin, MovementActor actor, MovementRules rules)
    {
        var entry = Schedule(map, cells, origin, actor, rules);
        var result = entry.Task.GetAwaiter().GetResult();
        Merge(entry, result); entry.Consumers++;
        RuleMetrics.Count("ai.roundNavigation.consumed");
        return result.Range;
    }
    internal int[] Components(HexMap map, MovementCell[] cells, MovementActor actor, MovementRules rules)
    {
        var normalized = Canonical(cells, actor.Camp);
        var normalizedActor = actor with { Camp = "self", Remaining = actor.FullBudget };
        var key = new Key(normalized.Id, map.Width, map.Height, -1, normalizedActor, rules);
        if (components.TryGetValue(key, out var ready))
        { RuleMetrics.Count("ai.roundNavigation.componentsReused"); return ready; }
        using var phase = RuleMetrics.Measure("ai.roundNavigation.components");
        int[] result;
        if (!dependencies.TryComponents(map, normalized.Cells, normalizedActor, rules, out result))
        {
            var reads = dependencies.Enabled ? new NavigationDependencies.Reads(normalized.Cells) : null;
            result = Movement.Components(map, (IReadOnlyList<MovementCell>?)reads ?? normalized.Cells, normalizedActor, rules);
            if (reads != null) dependencies.StoreComponents(map, normalizedActor, rules, reads.Seal(), result);
            RuleMetrics.Count("ai.roundNavigation.componentsSolved");
        }
        if (components.Count == 64) components.Remove(componentOrder.Dequeue());
        components.Add(key, result); componentOrder.Enqueue(key);
        return result;
    }
    internal IReadOnlyDictionary<int, long> DistancesForAdvance(HexMap map, MovementCell[] cells,
        IReadOnlyCollection<int> goals, MovementActor actor, MovementRules rules, int origin,
        IReadOnlyCollection<int> landings, long limit)
    {
        var normalized = Canonical(cells, actor.Camp);
        var normalizedActor = actor with { Camp = "self" };
        // Validate before consulting a certificate, including on a cache hit.
        map.Check(origin);
        foreach (int cell in goals) map.Check(cell);
        foreach (int cell in landings) map.Check(cell);
        if (cells.Length != map.Count || actor.FullBudget < 1 || actor.Remaining < 0 || actor.Remaining > actor.FullBudget)
            throw new RuleViolation("movement.state", "Map/actor movement state is inconsistent");
        if (limit < 0) throw new RuleViolation("movement.search_budget", "Search cost budget cannot be negative");
        var key = new GoalKey(new(normalized.Id, map.Width, map.Height, origin, normalizedActor, rules),
            string.Join(",", goals.OrderBy(value => value)), string.Join(",", landings.OrderBy(value => value)));
        if (advanceActor != key.Movement)
        {
            foreach (var old in advances.Values) old.Search.Dispose();
            advances.Clear(); advanceOrder.Clear(); completedAdvances.Clear(); actorSearchCells = 0; advanceActor = key.Movement;
        }
        if (dependencies.Enabled && completedAdvances.TryGetValue((key, limit), out var completed))
        { RuleMetrics.Count("ai.dependencies.sameUnitGoalReuse"); return completed; }
        if (!advances.TryGetValue(key, out var entry))
        {
            // Prepare a whole relaxed field only after this actor has already
            // paid enough actual search work to amortize it. Cheap rear-area
            // decisions retain the original geometric A*.
            Func<int, long>? potential = dependencies.Enabled && actorSearchCells >= Math.Max(512, map.Count / 4)
                ? dependencies.Potentials.For(map, normalized.Cells, normalizedActor, rules, origin, landings) : null;
            if (advances.Count == 16)
            {
                // Keep the first bounded goals: the no-progress fallback visits
                // these first again. A rolling tail would evict every useful
                // frontier just before the wider retry reaches it.
                using var overflow = new Movement.AdvanceSearch(map, normalized.Cells,
                    goals, normalizedActor, rules, origin, landings, limit, potential: potential);
                RuleMetrics.Count("ai.roundNavigation.goalOverflow");
                while (!overflow.Advance()) { }
                actorSearchCells += overflow.ExpandedCells;
                Remember(overflow.Result);
                return overflow.Result;
            }
            entry = new(new Movement.AdvanceSearch(map, normalized.Cells,
                goals, normalizedActor, rules, origin, landings, limit, potential: potential), limit);
            advances.Add(key, entry); advanceOrder.Enqueue(key);
            RuleMetrics.Count("ai.roundNavigation.goalStarted");
        }
        else if (limit > entry.Limit)
        {
            entry.Search.Extend(limit); entry = entry with { Limit = limit }; advances[key] = entry;
            RuleMetrics.Count("ai.roundNavigation.goalResumed");
        }
        else RuleMetrics.Count("ai.roundNavigation.goalJoined");
        using var phase = RuleMetrics.Measure("ai.roundNavigation.goalSearch");
        int expandedBefore = entry.Search.ExpandedCells;
        while (!entry.Search.Advance()) { }
        actorSearchCells += entry.Search.ExpandedCells - expandedBefore;
        // A wider completed search may serve a later bounded request, but that
        // request must see exactly its original budget's finalized distances.
        var answer = limit >= entry.Limit ? entry.Search.Result
            : entry.Search.Result.Where(pair => pair.Value <= limit).ToDictionary(pair => pair.Key, pair => pair.Value);
        Remember(answer); return answer;

        void Remember(IReadOnlyDictionary<int, long> result)
        {
            if (dependencies.Enabled && completedAdvances.Count < 4096 && !advances.ContainsKey(key))
                completedAdvances[(key, limit)] = result;
        }

    }
    internal void Prime(WorldState state, WorldAiRules rules)
    {
        if (workers == 1) return;
        if (primedFaction == state.ActiveFaction && primedRound == state.Round) return;
        primedFaction = state.ActiveFaction; primedRound = state.Round;
        var map = new HexMap(state.Width, state.Height);
        var enemies = state.Units.Where(unit => WorldDiplomacy.Hostile(state, state.ActiveFaction, unit.Owner, rules.NeutralCamps))
            .Select(unit => unit.Cell).ToArray();
        int Distance(UnitState unit) => enemies.Length == 0 ? int.MaxValue : enemies.Min(cell => map.Distance(unit.Cell, cell));
        var units = state.Units.Where(unit => unit.Owner == state.ActiveFaction && unit.RemainingMovement > 0
                && unit.Combatant.Profile.Movement > 0 && unit.Morale.Effective != -3)
            .OrderByDescending(Distance).ThenBy(unit => unit.Cell).ThenBy(unit => unit.Id, StringComparer.Ordinal).Take(16);
        foreach (var unit in units)
        {
            var context = WorldActions.MovementContext(state, unit, rules.Movement);
            var search = WorldUnitLayers.Air(state, unit)
                ? rules.Movement.Search with { AllowFirstStepOverdraw = false, AllowOverdrawnEntry = false } : rules.Movement.Search;
            Schedule(map, context.Cells, unit.Cell, context.Actor, search);
            RuleMetrics.Count("ai.roundNavigation.prefetched");
        }
    }
    public void Dispose()
    {
        cancellation.Cancel();
        foreach (var entry in work.Values) Retire(entry);
        work.Clear(); maps.Clear(); sourceMaps.Clear(); components.Clear(); componentOrder.Clear();
        workOrder.Clear();
        mapOrder.Clear();
        foreach (var entry in advances.Values) entry.Search.Dispose();
        advances.Clear(); advanceOrder.Clear();
        slots.Dispose(); cancellation.Dispose();
    }
}
