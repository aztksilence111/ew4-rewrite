using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public sealed class HexMap
{
    private sealed class Topology
    {
        internal readonly int[] Neighbors, Q, R;
        internal Topology(int width, int height)
        {
            int count = checked(width * height);
            Neighbors = new int[checked(count * 6)]; Q = new int[count]; R = new int[count];
            int At(int x, int y) => x >= 0 && x < width && y >= 0 && y < height ? x + y * width : -1;
            for (int cell = 0; cell < count; cell++)
            {
                int x = cell % width, y = cell / width, odd = y % 2, start = cell * 6;
                Q[cell] = x - (y - odd) / 2; R[cell] = y;
                Neighbors[start] = At(x + 1, y); Neighbors[start + 1] = At(x + odd, y + 1);
                Neighbors[start + 2] = At(x + odd - 1, y + 1); Neighbors[start + 3] = At(x - 1, y);
                Neighbors[start + 4] = At(x + odd - 1, y - 1); Neighbors[start + 5] = At(x + odd, y - 1);
            }
        }
    }
    private static readonly object topologyGate = new();
    private static readonly Dictionary<(int Width, int Height), Topology> topologies = new();
    private readonly Topology? topology;
    public int Width { get; }
    public int Height { get; }
    public int Count { get; }
    public HexMap(int width, int height)
    {
        if (width <= 0 || height <= 0) throw new RuleViolation("map.dimensions", "Map dimensions must be positive");
        Width = width; Height = height; Count = checked(width * height);
        // Geometry is independent of terrain, ownership and turn state. Bound
        // the shared cache to four medium/large maps; unusual sizes keep the
        // arithmetic path. No player state or mutable cells enter this cache.
        if (Count is >= 512 and <= 131072)
            lock (topologyGate)
            {
                if (!topologies.TryGetValue((width, height), out topology))
                {
                    if (topologies.Count >= 4) topologies.Remove(topologies.Keys.First());
                    topologies.Add((width, height), topology = new(width, height));
                }
            }
    }
    public int Index(int column, int row) =>
        column >= 0 && column < Width && row >= 0 && row < Height ? column + row * Width : -1;
    public void Check(int cell)
    {
        if (cell < 0 || cell >= Count) throw new RuleViolation("map.cell", $"Cell outside map: {cell}");
    }
    public int Neighbor(int cell, int direction)
    {
        Check(cell);
        if (direction < 0 || direction >= 6) throw new ArgumentOutOfRangeException(nameof(direction));
        if (topology != null) return topology.Neighbors[cell * 6 + direction];
        int x = cell % Width, y = cell / Width, odd = y % 2;
        return direction switch
        {
            0 => Index(x + 1, y), 1 => Index(x + odd, y + 1), 2 => Index(x + odd - 1, y + 1),
            3 => Index(x - 1, y), 4 => Index(x + odd - 1, y - 1), _ => Index(x + odd, y - 1)
        };
    }
    public int Distance(int from, int to)
    {
        Check(from); Check(to);
        if (topology != null)
        {
            int q = topology.Q[to] - topology.Q[from], r = topology.R[to] - topology.R[from];
            return Math.Max(Math.Max(Math.Abs(q), Math.Abs(r)), Math.Abs(q + r));
        }
        int r1 = from / Width, r2 = to / Width;
        int q1 = from % Width - (r1 - r1 % 2) / 2, q2 = to % Width - (r2 - r2 % 2) / 2;
        int dq = q2 - q1, dr = r2 - r1;
        return Math.Max(Math.Max(Math.Abs(dq), Math.Abs(dr)), Math.Abs(dq + dr));
    }

    public IEnumerable<int> Within(int center, int radius, bool includeCenter = false)
    {
        Check(center);
        if (radius < 0) throw new RuleViolation("map.radius", "Neighborhood radius cannot be negative");
        int x = center % Width, y = center / Width;
        int left = (int)Math.Max(0L, (long)x - radius), right = (int)Math.Min(Width - 1L, (long)x + radius);
        int top = (int)Math.Max(0L, (long)y - radius), bottom = (int)Math.Min(Height - 1L, (long)y + radius);
        for (int row = top; row <= bottom; row++)
            for (int column = left; column <= right; column++)
            {
                int cell = Index(column, row);
                if ((includeCenter || cell != center) && Distance(center, cell) <= radius) yield return cell;
            }
    }
}

public enum TerrainBarrier { None, Mountain, Ocean }

public sealed record MovementCell
{
    public bool Active { get; init; } = true;
    public TerrainBarrier Barrier { get; init; }
    public bool CanTraverse() => Active && Barrier == TerrainBarrier.None;
    public bool Sea { get; init; }
    public int TerrainCost { get; init; } = 3;
    public int MinimumEntryCost { get; init; }
    public int? LandCostCap { get; init; }
    public byte BlockedSeaEdges { get; init; }
    public byte RiverEdges { get; init; }
    public byte BridgeEdges { get; init; }
    public string? OccupantCamp { get; init; }
}

public sealed record MovementActor
{
    public string Category { get; init; } = "infantry";
    public string Camp { get; init; } = "";
    public bool Transport { get; init; }
    public bool Geography { get; init; }
    public int FreeRiverCrossings { get; init; }
    public bool IgnoreRivers { get; init; }
    public int FullBudget { get; init; }
    public int Remaining { get; init; }
}

public sealed record MovementRules
{
    public int BaseLandCost { get; init; } = 3;
    public int SeaCost { get; init; } = 1;
    public bool BlockEnemyOccupied { get; init; } = true;
    public bool AllowOverdrawnEntry { get; init; }
    public bool AllowFirstStepOverdraw { get; init; } = true;
}

public sealed record ReachableCell(int Cell, int Remaining, IReadOnlyList<int> Path);

public static class Movement
{
    // Native 0x8dbd4 permits an over-budget entry only from the search origin.
    internal static bool CanEnter(int? cost, int budget, bool firstStep, MovementRules rules) =>
        cost.HasValue && budget > 0 && (cost.Value <= budget || rules.AllowOverdrawnEntry
            || firstStep && rules.AllowFirstStepOverdraw);

    // Native 0x8dd7c caps searches starting at sea in a transport to two points.
    // Keep an exhausted or partially spent budget exhausted/partial for custom move rules.
    public static MovementActor AtOrigin(MovementActor actor, MovementCell origin) =>
        actor.Transport && actor.Category != "naval" && origin.Sea
            ? actor with { FullBudget = Math.Min(actor.FullBudget, 2), Remaining = Math.Min(actor.Remaining, 2) }
            : actor;

    // A necessary (not sufficient) reachability filter. Union either legal edge
    // direction so one-way coasts can never cause a reachable target to be rejected.
    internal static int[] Components(HexMap map, IReadOnlyList<MovementCell> cells, MovementActor actor, MovementRules rules)
    {
        var labels = Enumerable.Repeat(-1, map.Count).ToArray();
        var queue = new Queue<int>();
        int component = 0;
        for (int start = 0; start < map.Count; start++)
        {
            if (labels[start] >= 0 || !cells[start].CanTraverse()) continue;
            labels[start] = component; queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int from = queue.Dequeue();
                for (int direction = 0; direction < 6; direction++)
                {
                    int to = map.Neighbor(from, direction);
                    if (to < 0 || !cells[to].CanTraverse() || labels[to] >= 0) continue;
                    int? forward = EntryCost(cells[from], cells[to], (direction + 3) % 6, actor, rules);
                    int? reverse = EntryCost(cells[to], cells[from], direction, actor, rules);
                    bool Legal(int? cost) => CanEnter(cost, actor.FullBudget, true, rules);
                    if (!Legal(forward) && !Legal(reverse)) continue;
                    labels[to] = component; queue.Enqueue(to);
                }
            }
            component++;
        }
        return labels;
    }
    // Reverse Dijkstra measures long routes without replacing the actor's per-turn budget.
    public static IReadOnlyDictionary<int, long> DistancesTo(HexMap map, IReadOnlyList<MovementCell> cells,
        IReadOnlyCollection<int> destinations, MovementActor actor, MovementRules? configuration = null)
    {
        if (cells.Count != map.Count || actor.FullBudget < 1 || actor.Remaining < 0 || actor.Remaining > actor.FullBudget)
            throw new RuleViolation("movement.state", "Map/actor movement state is inconsistent");
        var rules = configuration ?? new();
        var distances = new DistanceField(map.Count);
        using var queue = new DistanceQueue();
        foreach (int cell in destinations)
        {
            map.Check(cell);
            if (!cells[cell].CanTraverse()) continue;
            if (distances.TryGetValue(cell, out long existing) && existing == 0) continue;
            distances.Set(cell, 0);
            queue.Add((0, cell));
        }
        while (queue.Count > 0)
        {
            var current = queue.RemoveMin();
            if (distances[current.Cell] != current.Cost) continue;
            for (int direction = 0; direction < 6; direction++)
            {
                int previous = map.Neighbor(current.Cell, direction);
                if (previous < 0 || !cells[previous].CanTraverse()) continue;
                int? cost = EntryCost(cells[previous], cells[current.Cell], direction, actor, rules);
                if (!CanEnter(cost, actor.FullBudget, true, rules)) continue;
                long total = checked(current.Cost + cost!.Value);
                if (distances.TryGetValue(previous, out long old) && old <= total) continue;
                distances.Set(previous, total);
                queue.Add((total, previous));
            }
        }
        return distances;
    }

    internal static IReadOnlyDictionary<int, long> DistancesFrom(HexMap map, IReadOnlyList<MovementCell> cells,
        int origin, MovementActor actor, MovementRules rules)
    {
        map.Check(origin);
        if (cells.Count != map.Count || actor.FullBudget < 1 || actor.Remaining < 0 || actor.Remaining > actor.FullBudget)
            throw new RuleViolation("movement.state", "Map/actor movement state is inconsistent");
        var distances = new DistanceField(map.Count);
        if (!cells[origin].CanTraverse()) return distances;
        using var queue = new DistanceQueue();
        distances.Set(origin, 0); queue.Add((0, origin));
        while (queue.Count > 0)
        {
            var current = queue.RemoveMin();
            if (distances[current.Cell] != current.Cost) continue;
            for (int direction = 0; direction < 6; direction++)
            {
                int next = map.Neighbor(current.Cell, direction);
                if (next < 0 || !cells[next].CanTraverse()) continue;
                int? cost = EntryCost(cells[current.Cell], cells[next], (direction + 3) % 6, actor, rules);
                if (!CanEnter(cost, actor.FullBudget, true, rules)) continue;
                long total = checked(current.Cost + cost!.Value);
                if (distances.TryGetValue(next, out long old) && old <= total) continue;
                distances.Set(next, total); queue.Add((total, next));
            }
        }
        return distances;
    }

    // Only finalized requested distances escape. Once the origin is settled,
    // every strictly closer landing has already been settled, including zero edges.
    internal static IReadOnlyDictionary<int, long> DistancesForAdvance(HexMap map, IReadOnlyList<MovementCell> cells,
        IReadOnlyCollection<int> destinations, MovementActor actor, MovementRules rules, int origin,
        IReadOnlyCollection<int> landings, long maximumCost = long.MaxValue)
    {
        using var work = new AdvanceSearch(map, cells, destinations, actor, rules, origin, landings, maximumCost);
        while (!work.Advance()) { }
        return work.Result;
    }

    internal sealed class AdvanceSearch : IDisposable
    {
        private readonly HexMap map;
        private readonly IReadOnlyList<MovementCell> cells;
        private readonly MovementActor actor;
        private readonly MovementRules rules;
        private readonly int origin;
        private long maximumCost;
        private readonly int landingRadius;
        private readonly Func<int, long>? potential;
        private long LowerBound(int cell) => Math.Max(Math.Max(0, map.Distance(cell, origin) - landingRadius), potential?.Invoke(cell) ?? 0);
        private readonly HashSet<int> requested;
        private long[]? costs;
        private readonly DistanceQueue queue;
        private bool complete;
        private bool budgetStopped;
        internal int ExpandedCells { get; private set; }
        internal Dictionary<int, long> Result { get; } = new();
        internal void Extend(long limit)
        {
            if (limit <= maximumCost) return;
            maximumCost = limit;
            if (budgetStopped) { complete = false; budgetStopped = false; }
        }
        internal AdvanceSearch(HexMap map, IReadOnlyList<MovementCell> cells, IReadOnlyCollection<int> destinations,
            MovementActor actor, MovementRules rules, int origin, IReadOnlyCollection<int> landings,
            long maximumCost = long.MaxValue, Func<int, long>? potential = null)
        {
            map.Check(origin);
            if (cells.Count != map.Count || actor.FullBudget < 1 || actor.Remaining < 0 || actor.Remaining > actor.FullBudget)
                throw new RuleViolation("movement.state", "Map/actor movement state is inconsistent");
            if (maximumCost < 0) throw new RuleViolation("movement.search_budget", "Search cost budget cannot be negative");
            this.map = map; this.cells = cells; this.actor = actor; this.rules = rules; this.origin = origin;
            this.maximumCost = maximumCost;
            this.potential = potential;
            requested = new HashSet<int>(landings) { origin };
            foreach (int cell in requested) map.Check(cell);
            // Every edge costs at least one. Distance to the ball containing
            // every requested landing is an admissible, consistent A* bound.
            // It is zero at every requested cell, so settling the origin still
            // settles every strictly closer landing first.
            landingRadius = requested.Max(cell => map.Distance(cell, origin));
            // Validate all indices before acquiring pooled search storage.
            foreach (int cell in destinations) map.Check(cell);
            queue = new();
            costs = ArrayPool<long>.Shared.Rent(map.Count);
            Array.Fill(costs, -1L, 0, map.Count);
            foreach (int cell in destinations)
            {
                if (!cells[cell].CanTraverse() || costs[cell] == 0) continue;
                long bound = LowerBound(cell);
                if (bound == long.MaxValue) continue;
                costs[cell] = 0;
                queue.Add((bound, cell));
            }
        }
        internal bool Advance()
        {
            RoundPlanningContext.CheckCancellation();
            if (costs == null) throw new ObjectDisposedException(nameof(AdvanceSearch));
            if (complete) return true;
            for (int visits = 0; visits < 128 && queue.Count > 0; visits++)
            {
                var current = queue.RemoveMin();
                long currentCost = current.Cost - LowerBound(current.Cell);
                if (costs[current.Cell] != currentCost) continue;
                if (current.Cost > maximumCost)
                { queue.Add(current); budgetStopped = true; complete = true; break; }
                ExpandedCells++;
                if (requested.Remove(current.Cell)) Result.Add(current.Cell, currentCost);
                if (current.Cell == origin || requested.Count == 0) { complete = true; break; }
                for (int direction = 0; direction < 6; direction++)
                {
                    int previous = map.Neighbor(current.Cell, direction);
                    if (previous < 0 || !cells[previous].CanTraverse()) continue;
                    int? cost = EntryCost(cells[previous], cells[current.Cell], direction, actor, rules);
                    if (!CanEnter(cost, actor.FullBudget, true, rules)) continue;
                    long total = checked(currentCost + cost!.Value);
                    if (costs[previous] >= 0 && costs[previous] <= total) continue;
                    long bound = LowerBound(previous);
                    if (bound == long.MaxValue) continue;
                    costs[previous] = total;
                    queue.Add((checked(total + bound), previous));
                }
            }
            complete |= queue.Count == 0;
            RuleMetrics.Count("planning.search.slices");
            return complete;
        }
        public void Dispose()
        {
            if (costs == null) return;
            queue.Dispose();
            ArrayPool<long>.Shared.Return(costs); costs = null;
        }
    }

    // Results own their arrays. Only the temporary heap buffer is returned to a
    // pool, so cached fields and nested searches cannot overwrite each other.
    private sealed class DistanceField : IReadOnlyDictionary<int, long>
    {
        private readonly long[] costs;
        private readonly int[] keys;
        public int Count { get; private set; }
        internal DistanceField(int size)
        {
            costs = new long[size]; keys = new int[size];
            Array.Fill(costs, -1L);
        }
        internal void Set(int cell, long cost)
        {
            if (costs[cell] < 0) keys[Count++] = cell;
            costs[cell] = cost;
        }
        public long this[int key] => TryGetValue(key, out long value) ? value : throw new KeyNotFoundException();
        public bool ContainsKey(int key) => key >= 0 && key < costs.Length && costs[key] >= 0;
        public bool TryGetValue(int key, out long value)
        {
            if (ContainsKey(key)) { value = costs[key]; return true; }
            value = default; return false;
        }
        public IEnumerable<int> Keys { get { for (int i = 0; i < Count; i++) yield return keys[i]; } }
        public IEnumerable<long> Values { get { for (int i = 0; i < Count; i++) yield return costs[keys[i]]; } }
        public IEnumerator<KeyValuePair<int, long>> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return new(keys[i], costs[keys[i]]);
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class DistanceQueue : IDisposable
    {
        private (long Cost, int Cell)[] items = ArrayPool<(long, int)>.Shared.Rent(256);
        public int Count { get; private set; }
        private static bool Before((long Cost, int Cell) a, (long Cost, int Cell) b) =>
            a.Cost < b.Cost || a.Cost == b.Cost && a.Cell < b.Cell;
        internal void Add((long Cost, int Cell) item)
        {
            if (Count == items.Length)
            {
                var larger = ArrayPool<(long, int)>.Shared.Rent(checked(items.Length * 2));
                Array.Copy(items, larger, Count);
                ArrayPool<(long, int)>.Shared.Return(items);
                items = larger;
            }
            int index = Count++;
            while (index > 0)
            {
                int parent = (index - 1) / 2;
                if (!Before(item, items[parent])) break;
                items[index] = items[parent]; index = parent;
            }
            items[index] = item;
        }
        internal (long Cost, int Cell) RemoveMin()
        {
            var result = items[0];
            var last = items[--Count];
            int index = 0;
            while (index * 2 + 1 < Count)
            {
                int child = index * 2 + 1;
                if (child + 1 < Count && Before(items[child + 1], items[child])) child++;
                if (!Before(items[child], last)) break;
                items[index] = items[child]; index = child;
            }
            if (Count > 0) items[index] = last;
            return result;
        }
        public void Dispose() => ArrayPool<(long, int)>.Shared.Return(items);
    }

    public static int? EntryCost(MovementCell from, MovementCell to, int enteringEdge, MovementActor actor, MovementRules rules)
    {
        if (enteringEdge < 0 || enteringEdge >= 6 || rules.BaseLandCost <= 0 || rules.SeaCost <= 0 || to.TerrainCost <= 0)
            throw new RuleViolation("movement.configuration", "Invalid edge or movement cost");
        if (!from.CanTraverse() || !to.CanTraverse() || (rules.BlockEnemyOccupied && to.OccupantCamp != null && to.OccupantCamp != actor.Camp)) return null;
        int cost;
        if (to.Sea)
        {
            if ((to.BlockedSeaEdges & (1 << enteringEdge)) != 0 || (actor.Category != "naval" && !actor.Transport)) return null;
            cost = rules.SeaCost;
        }
        else
        {
            if (actor.Category == "naval") return null;
            cost = actor.Category == "infantry" || actor.Geography ? rules.BaseLandCost : to.TerrainCost;
            if(to.LandCostCap is {} cap)cost=Math.Min(cost,Math.Max(1,cap));
        }
        if ((actor.Transport && from.Sea != to.Sea)
            || (!actor.IgnoreRivers && (to.RiverEdges & (1 << enteringEdge)) != 0 && (to.BridgeEdges & (1 << enteringEdge)) == 0))
            cost = actor.FullBudget;
        return Math.Max(cost, to.MinimumEntryCost);
    }

    public static IReadOnlyDictionary<int, ReachableCell> Reachable(HexMap map, IReadOnlyList<MovementCell> cells,
        int origin, MovementActor actor, MovementRules? configuration = null)
    {
        map.Check(origin);
        if (cells.Count != map.Count || actor.FullBudget < 0 || actor.Remaining < 0 || actor.Remaining > actor.FullBudget)
            throw new RuleViolation("movement.state", "Map/actor movement state is inconsistent");
        var rules = configuration ?? new MovementRules();
        if (!cells[origin].CanTraverse()) return new Dictionary<int, ReachableCell>();
        actor = AtOrigin(actor, cells[origin]);
        if (actor.FreeRiverCrossings > 0) return ReachableWithRiver(map, cells, origin, actor, rules);
        var remaining = new Dictionary<int, int> { [origin] = actor.Remaining };
        var parents = new Dictionary<int, int>();
        // Use the same ordered heap as long-route searches. Strict budget
        // improvements prevent duplicate (budget, cell) entries; stale entries
        // are rejected below, preserving the old tree's tie and parent order.
        using var queue = new DistanceQueue();
        queue.Add((-actor.Remaining, origin));
        while (queue.Count > 0)
        {
            var current = queue.RemoveMin();
            int budget = checked((int)-current.Cost);
            if (remaining[current.Cell] != budget || budget <= 0) continue;
            for (int direction = 0; direction < 6; direction++)
            {
                int next = map.Neighbor(current.Cell, direction);
                if (next < 0) continue;
                int? cost = EntryCost(cells[current.Cell], cells[next], (direction + 3) % 6, actor, rules);
                if (!CanEnter(cost, budget, current.Cell == origin, rules)) continue;
                int rest = checked(budget - cost!.Value);
                if (remaining.TryGetValue(next, out int previous) && previous >= rest) continue;
                remaining[next] = rest;
                parents[next] = current.Cell;
                queue.Add((-rest, next));
            }
        }
        // Store predecessor links during search. Materialize paths only on request.
        return new Reachability(remaining, parents, origin);
    }

    private static IReadOnlyDictionary<int, ReachableCell> ReachableWithRiver(HexMap map, IReadOnlyList<MovementCell> cells,
        int origin, MovementActor actor, MovementRules rules)
    {
        // Keep separate labels before/after the one waived edge. A cheaper path
        // to a cell must not erase a more expensive path that still has its waiver.
        var start = (Cell: origin, Free: actor.FreeRiverCrossings);
        var budgets = new Dictionary<(int Cell, int Free), int> { [start] = actor.Remaining };
        var parents = new Dictionary<(int Cell, int Free), (int Cell, int Free)>();
        var queue = new SortedSet<(int Negative, int Cell, int Free)> { (-actor.Remaining, origin, actor.FreeRiverCrossings) };
        while (queue.Count > 0)
        {
            var item = queue.Min; queue.Remove(item); var key = (item.Cell, item.Free); int budget = -item.Negative;
            if (budgets[key] != budget || budget <= 0) continue;
            for (int d = 0; d < 6; d++)
            {
                int cell = map.Neighbor(item.Cell, d); if (cell < 0) continue;
                var to = cells[cell]; int edge = (d + 3) % 6;
                bool cross = item.Free > 0 && !cells[item.Cell].Sea && !to.Sea && (to.RiverEdges & (1 << edge)) != 0 && (to.BridgeEdges & (1 << edge)) == 0;
                int? cost = EntryCost(cells[item.Cell], cross ? to with { RiverEdges = (byte)(to.RiverEdges & ~(1 << edge)) } : to, edge, actor, rules);
                if (!CanEnter(cost, budget, key == start, rules)) continue;
                var next = (cell, item.Free - (cross ? 1 : 0)); int rest = budget - cost!.Value;
                if (budgets.TryGetValue(next, out int old) && old >= rest) continue;
                budgets[next] = rest; parents[next] = key; queue.Add((-rest, next.cell, next.Item2));
            }
        }
        var result = new Dictionary<int, ReachableCell>();
        foreach (var row in budgets.GroupBy(p => p.Key.Cell))
        {
            var best = row.OrderByDescending(p => p.Value).ThenByDescending(p => p.Key.Free).First();
            var key = best.Key; var path = new List<int> { key.Cell };
            while (key != start) { key = parents[key]; path.Add(key.Cell); } path.Reverse();
            result.Add(row.Key, new(row.Key, best.Value, path));
        }
        return result;
    }

    private sealed class Reachability : IReadOnlyDictionary<int, ReachableCell>
    {
        private readonly Dictionary<int, int> remaining;
        private readonly Dictionary<int, int> parents;
        private readonly int origin;
        public Reachability(Dictionary<int, int> remaining, Dictionary<int, int> parents, int origin)
        { this.remaining = remaining; this.parents = parents; this.origin = origin; }
        public int Count => remaining.Count;
        public IEnumerable<int> Keys => remaining.Keys;
        public IEnumerable<ReachableCell> Values => Keys.Select(key => this[key]);
        public ReachableCell this[int key]
        {
            get
            {
                int budget = remaining[key];
                var path = new List<int> { key };
                while (key != origin) { key = parents[key]; path.Add(key); }
                path.Reverse();
                return new ReachableCell(path[path.Count - 1], budget, path);
            }
        }
        public bool ContainsKey(int key) => remaining.ContainsKey(key);
        public bool TryGetValue(int key, out ReachableCell value)
        {
            if (!remaining.ContainsKey(key)) { value = null!; return false; }
            value = this[key]; return true;
        }
        public IEnumerator<KeyValuePair<int, ReachableCell>> GetEnumerator() =>
            Keys.Select(key => new KeyValuePair<int, ReachableCell>(key, this[key])).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
