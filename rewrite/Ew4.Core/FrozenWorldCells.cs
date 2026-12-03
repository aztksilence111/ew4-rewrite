using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Ew4.Core;

// Only this type owns its backing array. A caller's read-only wrapper is not proof.
internal sealed class FrozenWorldCells : IReadOnlyList<CellState>
{
    private readonly CellState[] cells;
    private readonly Dictionary<string, int> owners;
    private readonly int[] buildings;
    private readonly WeakReference<FrozenWorldCells>? predecessor;
    private readonly IReadOnlyList<int>? changed;
    private readonly object indexGate = new();
    private IReadOnlyDictionary<string, IReadOnlyList<int>>? ownedCells;
    private IReadOnlyDictionary<string, IReadOnlyList<int>>? inheritedOwnedCells;
    private (int Cell, string? Before, string? After)[]? indexChanges;
    private FrozenWorldCells(CellState[] owned)
    {
        cells = owned;
        var values = CellValueValidation.For(cells.Length);
        owners = new(StringComparer.Ordinal);
        var sites = new List<int>();
        for (int i = 0; i < cells.Length; i++)
        {
            var cell = cells[i];
            values.Validate(cell, i);
            if (cell.Owner != null) owners[cell.Owner] = owners.GetValueOrDefault(cell.Owner) + 1;
            if (cell.Terrain.Active && cell.BuildingKind != null) sites.Add(i);
        }
        buildings = sites.ToArray();
    }
    private FrozenWorldCells(CellState[] owned, FrozenWorldCells source, IEnumerable<int> touched)
    {
        cells = owned;
        owners = new(source.owners, StringComparer.Ordinal);
        buildings = source.buildings;
        var actual = new List<int>();
        foreach (int i in touched.OrderBy(i => i))
        {
            var old = source[i]; var cell = cells[i];
            // The private writer can change ownership only. Never let a future
            // writer silently inherit immutable-value or building proofs.
            if (cell != (old with { Owner = cell.Owner }))
                throw new InvalidOperationException("Ownership transfer changed a cell value");
            if (old.Owner == cell.Owner) continue;
            actual.Add(i);
            if (old.Owner is { } previous && --owners[previous] == 0) owners.Remove(previous);
            if (cell.Owner is { } next) owners[next] = owners.GetValueOrDefault(next) + 1;
        }
        predecessor = new(source);
        changed = Array.AsReadOnly(actual.ToArray());
        if (source.ownedCells != null)
        {
            // Candidates that never ask for targets pay no territory-set work.
            // Capture values, not the source snapshot or its backing array.
            inheritedOwnedCells = source.ownedCells;
            indexChanges = actual.Select(i => (i, source[i].Owner, cells[i].Owner)).ToArray();
        }
        RuleMetrics.Count("world.cells.inheritedValues", cells.Length);
        RuleMetrics.Count("world.cells.ownerChanges", actual.Count);
    }
    internal static IReadOnlyList<CellState> Copy(IReadOnlyList<CellState> source)
    {
        RuleMetrics.Count(source is FrozenWorldCells ? "world.cells.frozenReused" : "world.cells.frozenCreated");
        return source is FrozenWorldCells ? source : new FrozenWorldCells(source.ToArray());
    }
    // OwnershipBuffer revokes every write before transferring its private array.
    // Caller-owned lists must continue to use Copy, never this ownership transfer.
    internal static IReadOnlyList<CellState> TakeOwnership(CellState[] owned, IReadOnlyList<CellState> source, IEnumerable<int> touched)
    {
        RuleMetrics.Count("world.cells.ownershipTransferred");
        return source is FrozenWorldCells frozen && source.Count == owned.Length
            ? new FrozenWorldCells(owned, frozen, touched) : new FrozenWorldCells(owned);
    }
    // Weak links do not keep discarded map snapshots alive. Missing or long
    // lineage falls back to one exact comparison of the two owned endpoints.
    internal bool TryChangesFrom(FrozenWorldCells source, out IReadOnlyList<int> result)
    {
        var indexes = new HashSet<int>();
        var cursor = this;
        for (int depth = 0; depth < 64; depth++)
        {
            if (ReferenceEquals(cursor, source))
            {
                result = Array.AsReadOnly(indexes.Where(i => this[i] != source[i]).OrderBy(i => i).ToArray());
                return true;
            }
            if (cursor.changed == null || cursor.predecessor == null || !cursor.predecessor.TryGetTarget(out var parent)) break;
            indexes.UnionWith(cursor.changed);
            cursor = parent;
        }
        result = Array.Empty<int>(); return false;
    }
    internal IReadOnlyDictionary<string, IReadOnlyList<int>> OwnedCells
    {
        get
        {
            lock (indexGate)
            {
            if (ownedCells != null) return ownedCells;
            if (inheritedOwnedCells != null)
            {
                var inherited = inheritedOwnedCells.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                var edits = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
                HashSet<int> Edit(string owner)
                {
                    if (!edits.TryGetValue(owner, out var set))
                        edits.Add(owner, set = new(inherited.GetValueOrDefault(owner) ?? Array.Empty<int>()));
                    return set;
                }
                foreach (var change in indexChanges!)
                {
                    if (change.Before is { } old) Edit(old).Remove(change.Cell);
                    if (change.After is { } next) Edit(next).Add(change.Cell);
                }
                foreach (var (owner, set) in edits)
                {
                    if (set.Count == 0) inherited.Remove(owner);
                    else inherited[owner] = Array.AsReadOnly(set.OrderBy(i => i).ToArray());
                }
                inheritedOwnedCells = null; indexChanges = null;
                RuleMetrics.Count("queries.territory.inherited");
                return ownedCells = new ReadOnlyDictionary<string, IReadOnlyList<int>>(inherited);
            }
            RuleMetrics.Count("queries.territory.scanned", cells.Length);
            var groups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (int i = 0; i < cells.Length; i++)
                if (cells[i].Owner is { } owner)
                {
                    if (!groups.TryGetValue(owner, out var list)) groups.Add(owner, list = new());
                    list.Add(i);
                }
            return ownedCells = new ReadOnlyDictionary<string, IReadOnlyList<int>>(groups.ToDictionary(
                p => p.Key, p => (IReadOnlyList<int>)Array.AsReadOnly(p.Value.ToArray()), StringComparer.Ordinal));
            }
        }
    }
    internal void Validate(WorldState world, HashSet<string> factions)
    {
        if (owners.Keys.Any(owner => !factions.Contains(owner))) throw new RuleViolation("world.cell", "Invalid cell state or owner");
        if (world.ArmyCapacity != null)
            foreach (int index in buildings) WorldArmyCapacity.BuildingCapacity(world, cells[index]);
    }
    public int Count => cells.Length;
    public CellState this[int index] => cells[index];
    public IEnumerator<CellState> GetEnumerator() => ((IEnumerable<CellState>)cells).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
