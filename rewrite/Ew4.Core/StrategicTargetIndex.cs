using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

// Owned by immutable terrain snapshots. Ownership writers replace only touched
// 8x8 buckets; queries never rebuild this directory from the complete map.
internal sealed class StrategicTargetIndex
{
    private const int Side = 8;
    internal int Width { get; }
    internal int Height { get; }
    private readonly int columns;
    private sealed record Bucket(int[] Cells, IReadOnlyDictionary<string, int[]> Owners, int[] Valuable,
        int MinQ, int MaxQ, int MinR, int MaxR, int MinS, int MaxS);
    private readonly Bucket[] buckets;
    private readonly int[] valuableCells;
    private readonly Dictionary<string, int> groundCounts;
    private sealed class BucketOrderCache
    {
        internal readonly object Gate = new();
        internal readonly Dictionary<int, (int Distance, int Bucket)[]> Values = new();
        internal readonly Queue<int> Order = new();
    }
    private readonly BucketOrderCache bucketOrders;
    internal sealed record Selection(IReadOnlyList<(string Opponent, int Cell, bool HasUnit)> Goals,
        int TotalGoals, int OccupiedRadius, int EmptyRadius, int[] ReadBuckets);

    internal StrategicTargetIndex(int width, int height, IReadOnlyList<CellState> cells)
    {
        bucketOrders = new();
        Width = width; Height = height; columns = (width + Side - 1) / Side;
        var lists = Enumerable.Range(0, columns * ((height + Side - 1) / Side)).Select(_ => new List<int>()).ToArray();
        for (int i = 0; i < cells.Count; i++) lists[BucketOf(i)].Add(i);
        buckets = lists.Select(list => Build(list.ToArray(), cells)).ToArray();
        valuableCells = buckets.SelectMany(bucket => bucket.Valuable).ToArray();
        groundCounts = new(StringComparer.Ordinal);
        foreach (var bucket in buckets)
            foreach (var pair in bucket.Owners) groundCounts[pair.Key] = groundCounts.GetValueOrDefault(pair.Key) + pair.Value.Length;
        RuleMetrics.Count("ai.targets.indexInitialCells", cells.Count);
    }
    private StrategicTargetIndex(StrategicTargetIndex source, IReadOnlyList<CellState> before, IReadOnlyList<CellState> cells, IReadOnlyList<int> changed)
    {
        bucketOrders = source.bucketOrders;
        Width = source.Width; Height = source.Height; columns = source.columns;
        buckets = (Bucket[])source.buckets.Clone();
        groundCounts = new(source.groundCounts, StringComparer.Ordinal);
        var touched = new HashSet<int>();
        foreach (int cell in changed)
        {
            touched.Add(BucketOf(cell));
            if (!cells[cell].Terrain.CanTraverse()) continue;
            if (before[cell].Owner is { } old) groundCounts[old]--;
            if (cells[cell].Owner is { } owner) groundCounts[owner] = groundCounts.GetValueOrDefault(owner) + 1;
        }
        foreach (int bucket in touched) buckets[bucket] = Build(buckets[bucket].Cells, cells);
        bool valuableChanged = changed.Any(cell => before[cell].Objective != cells[cell].Objective
            || (before[cell].BuildingKind == null) != (cells[cell].BuildingKind == null));
        valuableCells = valuableChanged ? buckets.SelectMany(bucket => bucket.Valuable).ToArray() : source.valuableCells;
        RuleMetrics.Count(valuableChanged ? "ai.goals.valuableCellsRebuilt" : "ai.goals.valuableCellsShared");
        RuleMetrics.Count("ai.targets.indexChangedBuckets", touched.Count);
    }
    internal StrategicTargetIndex Successor(IReadOnlyList<CellState> before, IReadOnlyList<CellState> cells, IReadOnlyList<int> changed) =>
        changed.Count == 0 ? this : new(this, before, cells, changed);
    internal IEnumerable<int> Objectives(IReadOnlyList<CellState> cells)
    {
        foreach (var bucket in buckets)
            foreach (int cell in bucket.Valuable)
                if (cells[cell].Objective) yield return cell;
    }
    private int BucketOf(int cell) => cell % Width / Side + cell / Width / Side * columns;
    private (int Q, int R, int S) Coordinates(int cell)
    { int r = cell / Width, q = cell % Width - r / 2; return (q, r, q + r); }
    private Bucket Build(int[] indexes, IReadOnlyList<CellState> cells)
    {
        var owners = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        int minQ = int.MaxValue, maxQ = int.MinValue, minR = int.MaxValue, maxR = int.MinValue, minS = int.MaxValue, maxS = int.MinValue;
        foreach (int index in indexes)
        {
            var p = Coordinates(index);
            minQ = Math.Min(minQ, p.Q); maxQ = Math.Max(maxQ, p.Q); minR = Math.Min(minR, p.R); maxR = Math.Max(maxR, p.R);
            minS = Math.Min(minS, p.S); maxS = Math.Max(maxS, p.S);
            var cell = cells[index];
            if (cell.Owner is not { } owner || !cell.Terrain.CanTraverse()) continue;
            if (!owners.TryGetValue(owner, out var group)) owners.Add(owner, group = new());
            group.Add(index);
        }
        return new(indexes, owners.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal),
            indexes.Where(i => cells[i].Objective || cells[i].BuildingKind != null).ToArray(),
            minQ, maxQ, minR, maxR, minS, maxS);
    }
    private static int Gap(int value, int minimum, int maximum) => Math.Max(0, Math.Max(minimum - value, value - maximum));
    private int LowerBound(int cell, Bucket bucket)
    {
        var p = Coordinates(cell);
        return Math.Max(Gap(p.Q, bucket.MinQ, bucket.MaxQ), Math.Max(Gap(p.R, bucket.MinR, bucket.MaxR), Gap(p.S, bucket.MinS, bucket.MaxS)));
    }
    private static void Insert(int[] nearest, int distance)
    {
        for (int i = 0; i < nearest.Length; i++)
        {
            if (distance >= nearest[i]) continue;
            for (int j = nearest.Length - 1; j > i; j--) nearest[j] = nearest[j - 1];
            nearest[i] = distance; return;
        }
    }
    private (int Distance, int Bucket)[] OrderedBuckets(int origin)
    {
        // Bucket bounds are geometric, unchanged by ownership successors.
        lock (bucketOrders.Gate)
        {
            if (bucketOrders.Values.TryGetValue(origin, out var cached))
            { RuleMetrics.Count("ai.goals.bucketOrderReuse"); return cached; }
            var ordered = new (int Distance, int Bucket)[buckets.Length];
            for (int i = 0; i < ordered.Length; i++) ordered[i] = (LowerBound(origin, buckets[i]), i);
            Array.Sort(ordered, (a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Bucket.CompareTo(b.Bucket));
            if (bucketOrders.Values.Count == 128) bucketOrders.Values.Remove(bucketOrders.Order.Dequeue());
            bucketOrders.Values.Add(origin, ordered); bucketOrders.Order.Enqueue(origin);
            RuleMetrics.Count("ai.goals.bucketOrderPrepared"); return ordered;
        }
    }
    internal static IEnumerable<int> GroupCandidateCells(WorldState world, UnitState source, PlanningQueries queries,
        HashSet<string> hostile, StrategicTargetIndex? index, Selection? emptySelection = null,
        bool omitDuplicateOccupants = true) => index == null ? Enumerable.Range(0, world.Cells.Count)
            : (emptySelection ?? index.Query(world, source, queries, hostile, emptyOnly: omitDuplicateOccupants)).Goals.Select(g => g.Cell)
                .Concat(queries.Occupants.Keys).Concat(index.valuableCells).Distinct();
    internal static IEnumerable<(string Opponent, int Cell, bool HasUnit)> GroupGoals(WorldState world, UnitState source,
        PlanningQueries queries, HashSet<string> hostile, StrategicTargetIndex? index, bool omitDuplicateOccupants = true,
        Func<int, bool, bool>? candidateFilter = null, Selection? emptySelection = null)
    {
        // Group scores give every ordinary empty cell the same base value.
        // Keep all occupied/valuable cells and the nearest empty ring; a farther
        // ordinary empty cell cannot displace its six nearer alternatives in a
        // top-four result. This is independent of the world's storage type.
        var candidates = GroupCandidateCells(world, source, queries, hostile, index, emptySelection, omitDuplicateOccupants);
        bool air = WorldUnitLayers.Air(world, source), layered = WorldUnitLayers.Enabled(world);
        foreach (int id in candidates)
        {
            var cell = world.Cells[id];
            if (!(air ? cell.Terrain.Active : cell.Terrain.CanTraverse())) continue;
            var all = queries.Occupants.GetValueOrDefault(id) ?? Array.Empty<UnitState>();
            if (candidateFilter != null && !candidateFilter(id, all.Length != 0)) continue;
            var stationed = layered ? all.Where(u => WorldUnitLayers.CanAttack(world, source, u)).ToArray() : all;
            bool enemy = stationed.Any(u => hostile.Contains(u.Owner));
            if (air && !enemy || stationed.Length > 0 && !enemy) continue;
            if (cell.Owner is { } owner && hostile.Contains(owner)) yield return (owner, id, stationed.Length > 0);
            foreach (string occupant in stationed.Where(u => hostile.Contains(u.Owner)).Select(u => u.Owner).Distinct(StringComparer.Ordinal))
                if (occupant != cell.Owner) yield return (occupant, id, true);
        }
    }
    internal Selection Query(WorldState world, UnitState source, PlanningQueries queries, HashSet<string> hostile, bool emptyOnly = false)
    {
        if (hostile.Count == 0) return new(Array.Empty<(string, int, bool)>(), 0, 8, 8, Array.Empty<int>());
        var map = new HexMap(Width, Height);
        bool layered = WorldUnitLayers.Enabled(world), air = WorldUnitLayers.Air(world, source);
        var occupied = new List<(string Opponent, int Cell, bool HasUnit)>();
        var empty = new List<(string Opponent, int Cell, bool HasUnit)>();
        var occupiedNearest = Enumerable.Repeat(int.MaxValue, 6).ToArray();
        var emptyNearest = Enumerable.Repeat(int.MaxValue, 6).ToArray();
        var targetable = new Dictionary<int, UnitState[]>();
        UnitState[] At(int cell)
        {
            if (targetable.TryGetValue(cell, out var found)) return found;
            if (!queries.Occupants.TryGetValue(cell, out var all)) return Array.Empty<UnitState>();
            return targetable[cell] = layered ? all.Where(unit => WorldUnitLayers.CanAttack(world, source, unit)).ToArray() : all;
        }
        int visitedUnits = 0, visitedCells = 0, blockedOwned = 0;
        // GroupGoals includes every occupied cell separately. Its nearest-empty
        // query does not need to build and rank the same occupied targets first.
        if (!emptyOnly) foreach (var pair in queries.Occupants)
        {
            visitedUnits += pair.Value.Length;
            var cell = world.Cells[pair.Key];
            if (!(air ? cell.Terrain.Active : cell.Terrain.CanTraverse())) continue;
            var stationed = At(pair.Key);
            if (!air && cell.Owner != null && hostile.Contains(cell.Owner) && stationed.Length > 0) blockedOwned++;
            if (stationed.Length == 0 || !stationed.Any(unit => hostile.Contains(unit.Owner))) continue;
            var owners = new HashSet<string>(StringComparer.Ordinal);
            if (cell.Owner != null && hostile.Contains(cell.Owner)) owners.Add(cell.Owner);
            foreach (var unit in stationed) if (hostile.Contains(unit.Owner)) owners.Add(unit.Owner);
            foreach (string owner in owners)
            {
                occupied.Add((owner, pair.Key, true));
                Insert(occupiedNearest, map.Distance(source.Cell, pair.Key));
            }
        }
        int total = checked(occupied.Count + (air ? 0 : hostile.Sum(owner => groundCounts.GetValueOrDefault(owner)) - blockedOwned));
        if (emptyOnly) RuleMetrics.Count("ai.targets.groupDuplicateUnitVisitsAvoided", world.Units.Count);
        int occupiedRadius = Math.Max(8, occupiedNearest[5]);
        occupied.RemoveAll(goal => map.Distance(source.Cell, goal.Cell) > occupiedRadius);
        var reads = new List<int>();
        if (!air)
        {
            foreach (var entry in OrderedBuckets(source.Cell))
            {
                if (entry.Distance > Math.Max(8, emptyNearest[5])) break;
                if (!buckets[entry.Bucket].Owners.Keys.Any(hostile.Contains)) continue;
                reads.Add(entry.Bucket);
                foreach (var pair in buckets[entry.Bucket].Owners)
                {
                    if (!hostile.Contains(pair.Key)) continue;
                    foreach (int cell in pair.Value)
                    {
                        visitedCells++;
                        if (At(cell).Length != 0) continue;
                        empty.Add((pair.Key, cell, false)); Insert(emptyNearest, map.Distance(source.Cell, cell));
                    }
                }
            }
        }
        int emptyRadius = Math.Max(8, emptyNearest[5]);
        empty.RemoveAll(goal => map.Distance(source.Cell, goal.Cell) > emptyRadius);
        occupied.AddRange(empty);
        RuleMetrics.Count("ai.targets.occupiedUnitsVisited", visitedUnits);
        RuleMetrics.Count("ai.targets.territoryCellsVisited", visitedCells);
        RuleMetrics.Count("ai.targets.bucketsVisited", reads.Count);
        RuleMetrics.Count("ai.targets.returned", occupied.Count);
        return new(occupied, total, occupiedRadius, emptyRadius, reads.ToArray());
    }

}
