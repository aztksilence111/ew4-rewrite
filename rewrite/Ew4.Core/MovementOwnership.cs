using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

// The only mutation capability is SetOwner; sealing revokes it before a proof escapes.
internal sealed class OwnershipBuffer
{
    private readonly IReadOnlyList<CellState> source;
    private CellState[]? cells;
    private Dictionary<int, string?>? ownerChanges;
    private readonly HashSet<int> touched = new();
    private bool sealedBuffer;
    internal OwnershipBuffer(IReadOnlyList<CellState> source)
    {
        this.source = source;
        // Only engine-owned immutable input can defer the copy. A caller wrapper
        // still snapshots immediately, before the caller could replace its entries.
        if (source is not FrozenWorldCells || !PlanningScope.FrozenSnapshots) CopyCells();
    }
    private void CopyCells()
    {
        cells = source.ToArray();
        RuleMetrics.Count("ownership.arraysCreated");
        RuleMetrics.Count("ownership.copiedCells", source.Count);
    }
    internal CellState this[int index] => cells != null ? cells[index]
        : ownerChanges != null && ownerChanges.TryGetValue(index, out var owner) ? source[index] with { Owner = owner }
        : source[index];
    internal IEnumerable<int> Touched => cells != null ? touched : ownerChanges != null ? ownerChanges.Keys : Array.Empty<int>();
    internal void SetOwner(int index, string? owner)
    {
        if (sealedBuffer) throw new InvalidOperationException("Ownership buffer is sealed");
        if (this[index].Owner == owner) return;
        if (cells == null && source is FrozenWorldCells && PlanningScope.FrozenSnapshots)
        {
            ownerChanges ??= new();
            if (source[index].Owner == owner) ownerChanges.Remove(index);
            else ownerChanges[index] = owner;
            return;
        }
        if (cells == null) CopyCells();
        cells![index] = cells[index] with { Owner = owner };
        touched.Add(index);
    }
    internal IReadOnlyList<CellState> Seal()
    {
        if (sealedBuffer) throw new InvalidOperationException("Ownership buffer is sealed");
        sealedBuffer = true;
        if (cells == null)
        {
            if (ownerChanges is { Count: > 0 }) return FrozenWorldCells.ApplyOwnerChanges(source, ownerChanges);
            RuleMetrics.Count("ownership.sharedUnchanged"); return source;
        }
        return PlanningScope.FrozenSnapshots ? FrozenWorldCells.TakeOwnership(cells, source, touched) : Array.AsReadOnly(cells);
    }
}

internal sealed class MovementOwnership
{
    internal WorldState Source { get; }
    internal IReadOnlyList<CellState> Cells { get; }
    internal IReadOnlyList<int> Changed { get; }
    private MovementOwnership(WorldState source, OwnershipBuffer buffer)
    {
        Source = source;
        Changed = Array.AsReadOnly(buffer.Touched.Where(i => source.Cells[i].Owner != buffer[i].Owner).OrderBy(i => i).ToArray());
        Cells = buffer.Seal();
    }
    internal static MovementOwnership Move(WorldState source, HexMap map, IReadOnlyCollection<int> occupied,
        IReadOnlyList<int> path, string owner, TerritoryMoveRules rules, bool capture = true, bool captureLanding = false)
        => Move(source, map, new HashSet<int>(occupied).Contains, path, owner, rules, capture, captureLanding);

    internal static MovementOwnership Move(WorldState source, HexMap map, Func<int, bool> occupied,
        IReadOnlyList<int> path, string owner, TerritoryMoveRules rules, bool capture = true, bool captureLanding = false)
    {
        var buffer = new OwnershipBuffer(source.Cells);
        if (!capture)
        {
            // An airborne composite deploys its ground component only at the
            // landing hex; flying over a district does not occupy its path.
            if (captureLanding && rules.ClaimEndpoint)
            {
                buffer.SetOwner(path[^1], owner);
                JurisdictionClaims.MoveOwners(source, buffer, new[] { path[0], path[^1] }, owner);
            }
            return new(source, buffer);
        }
        TerritoryClaims.MoveOwners(map, source.Cells, occupied, path, owner, rules, buffer);
        JurisdictionClaims.MoveOwners(source, buffer, path, owner);
        return new(source, buffer);
    }
}
