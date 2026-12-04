using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

// One serialized host request, independent of validation trust. Only immutable
// cell evidence may outlive a query scope. Mutable world/query data stays in
// PlanningScope with its existing callback invalidation boundaries.
internal sealed class WorldExecutionContext : IDisposable
{
    [ThreadStatic] private static WorldExecutionContext? current;
    private readonly WorldExecutionContext? previous = current;
    private readonly object requestIdentity = new();
    private readonly Queue<(FrozenWorldCells Before, FrozenWorldCells After, IReadOnlyList<int> Changes)> cells = new();
    private readonly Queue<WorldChangeFacts> transitions = new();
    internal WorldExecutionContext() { current = this; }
    internal static object? RequestIdentity => current?.requestIdentity;
    internal static WorldChangeFacts Compare(WorldState before, WorldState after)
    {
        if (current != null)
            foreach (var fact in current.transitions)
                if (ReferenceEquals(fact.Before, before) && ReferenceEquals(fact.After, after))
                { RuleMetrics.Count("changes.transaction.reused"); return fact; }
        var result = new WorldChangeFacts(before, after);
        if (current != null)
        {
            if (current.transitions.Count == 4) current.transitions.Dequeue();
            current.transitions.Enqueue(result);
        }
        RuleMetrics.Count("changes.transaction.observed");
        return result;
    }
    internal static void InvalidateChanges()
    {
        for (var context = current; context != null; context = context.previous)
        { context.transitions.Clear(); context.cells.Clear(); }
    }
    // Preserve what was actually presented, even if a later unknown callback
    // changes the live array. This grants no rule-validation or query proof.
    internal static IReadOnlyList<CellState> CaptureCells(IReadOnlyList<CellState> source) => source is FrozenWorldCells
        ? source : new ReadSnapshot(source);
    internal static IReadOnlyList<int> ChangedCells(IReadOnlyList<CellState> before, IReadOnlyList<CellState> after)
    {
        // IReadOnlyList and even identical wrapper identity do not prove that
        // caller-owned arrays have not been edited. Publish all in that case.
        if (before is not FrozenWorldCells && before is not ReadSnapshot || before.Count != after.Count)
        { RuleMetrics.Count("changes.cells.conservative"); return Enumerable.Range(0, after.Count).ToArray(); }
        if (before is not FrozenWorldCells old || after is not FrozenWorldCells next)
        {
            // The old presentation is owned; read the mutable current source
            // completely, without caching an identity-based proof about it.
            RuleMetrics.Count("changes.cells.mutableCompared", after.Count);
            return Array.AsReadOnly(Enumerable.Range(0, after.Count).Where(i => before[i] != after[i]).ToArray());
        }
        if (ReferenceEquals(old, next)) return Array.Empty<int>();
        if (current != null)
            foreach (var entry in current.cells)
                if (ReferenceEquals(entry.Before, old) && ReferenceEquals(entry.After, next))
                { RuleMetrics.Count("changes.cells.reused"); return entry.Changes; }
        IReadOnlyList<int> changes;
        if (next.TryChangesFrom(old, out changes)) RuleMetrics.Count("changes.cells.journal");
        else
        {
            RuleMetrics.Count("changes.cells.compared", after.Count);
            changes = Array.AsReadOnly(Enumerable.Range(0, after.Count).Where(i => old[i] != next[i]).ToArray());
        }
        if (current != null)
        {
            if (current.cells.Count == 8) current.cells.Dequeue();
            current.cells.Enqueue((old, next, changes));
        }
        return changes;
    }
    private sealed class ReadSnapshot(IReadOnlyList<CellState> source) : IReadOnlyList<CellState>
    {
        private readonly CellState[] values = source.ToArray();
        public int Count => values.Length;
        public CellState this[int index] => values[index];
        public IEnumerator<CellState> GetEnumerator() => ((IEnumerable<CellState>)values).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
    public void Dispose() { current = previous; }
}
