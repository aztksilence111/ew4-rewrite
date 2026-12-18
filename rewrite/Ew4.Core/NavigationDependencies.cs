using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

// Pure navigation tasks depend on the cells actually read, including rejected
// edges. No world/extension/validation proof is granted by this directory.
// Values published here are complete immutable results, never live frontiers.
internal sealed class NavigationDependencies
{
    internal bool Enabled { get; set; } = true;
    internal NavigationPotentials Potentials { get; } = new();
    private readonly object gate = new();
    internal sealed class Reads(MovementCell[] cells) : IReadOnlyList<MovementCell>
    {
        private readonly uint[] seen = new uint[(cells.Length + 31) / 32];
        private readonly List<int> indexes = new();
        public int Count => cells.Length;
        public MovementCell this[int index]
        {
            get
            {
                uint bit = 1u << (index & 31);
                if ((seen[index >> 5] & bit) == 0) { seen[index >> 5] |= bit; indexes.Add(index); }
                return cells[index];
            }
        }
        internal Certificate Seal() => new(cells, indexes.ToArray());
        public IEnumerator<MovementCell> GetEnumerator()
        { for (int i = 0; i < Count; i++) yield return this[i]; }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
    internal sealed class Certificate
    {
        // Canonical maps are scheduler-owned immutable arrays. Remember only
        // the last successful map, so checks do not retain an unbounded history.
        private readonly MovementCell[] source;
        private readonly int[] indexes;
        private MovementCell[] last;
        internal Certificate(MovementCell[] source, int[] indexes)
        { this.source = source; this.indexes = indexes; last = source; }
        internal bool Matches(MovementCell[] cells)
        {
            if (ReferenceEquals(last, cells)) return true;
            if (source.Length != cells.Length) return false;
            foreach (int index in indexes)
                if (source[index] != cells[index])
                { RuleMetrics.Count("ai.dependencies.readConflicts"); return false; }
            last = cells;
            RuleMetrics.Count("ai.dependencies.checkedCells", indexes.Length);
            return true;
        }
    }
    private sealed record RangeKey(int Width, int Height, int Origin, MovementActor Actor, MovementRules Rules);
    private sealed record ComponentKey(int Width, int Height, MovementActor Actor, MovementRules Rules);
    private sealed record Range(Certificate Reads, IReadOnlyDictionary<int, ReachableCell> Value);
    private sealed record Component(Certificate Reads, int[] Value);
    private readonly Dictionary<RangeKey, Range> ranges = new();
    private readonly Queue<RangeKey> rangeOrder = new();
    private readonly Dictionary<ComponentKey, Component> components = new();
    private readonly Queue<ComponentKey> componentOrder = new();
    private static MovementActor RouteActor(MovementActor actor) => actor with { Camp = "self", Remaining = actor.FullBudget };
    internal bool TryRange(HexMap map, MovementCell[] cells, int origin, MovementActor actor, MovementRules rules,
        out IReadOnlyDictionary<int, ReachableCell> result)
    {
        lock (gate)
        {
            result = null!;
            if (!Enabled || !ranges.TryGetValue(new(map.Width, map.Height, origin, actor, rules), out var entry)
                || !entry.Reads.Matches(cells)) return false;
            result = entry.Value; RuleMetrics.Count("ai.dependencies.rangeReuse"); return true;
        }
    }
    internal void StoreRange(HexMap map, int origin, MovementActor actor, MovementRules rules,
        Certificate reads, IReadOnlyDictionary<int, ReachableCell> result)
    {
        lock (gate)
        {
            var key = new RangeKey(map.Width, map.Height, origin, actor, rules);
            if (!ranges.ContainsKey(key)) rangeOrder.Enqueue(key);
            ranges[key] = new(reads, result);
            while (ranges.Count > 128) ranges.Remove(rangeOrder.Dequeue());
        }
    }
    internal bool TryComponents(HexMap map, MovementCell[] cells, MovementActor actor, MovementRules rules, out int[] result)
    {
        lock (gate)
        {
            result = null!;
            if (!Enabled || !components.TryGetValue(new(map.Width, map.Height, RouteActor(actor), rules), out var entry)
                || !entry.Reads.Matches(cells)) return false;
            result = entry.Value; RuleMetrics.Count("ai.dependencies.componentReuse"); return true;
        }
    }
    internal void StoreComponents(HexMap map, MovementActor actor, MovementRules rules, Certificate reads, int[] result)
    {
        lock (gate)
        {
            var key = new ComponentKey(map.Width, map.Height, RouteActor(actor), rules);
            if (!components.ContainsKey(key)) componentOrder.Enqueue(key);
            components[key] = new(reads, result);
            while (components.Count > 32) components.Remove(componentOrder.Dequeue());
        }
    }
}
