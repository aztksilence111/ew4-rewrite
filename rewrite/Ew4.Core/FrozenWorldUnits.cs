using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Ew4.Core;

// Engine-owned persistent pages. A movement candidate replaces one page, while
// unchanged units and pages remain shared. Public arrays never acquire ownership.
internal sealed class FrozenWorldUnits : IReadOnlyList<UnitState>
{
    private const int PageSize = 32;
    private readonly UnitState[][] pages;
    private Dictionary<string, int>? positions;
    private Dictionary<string, int[]>? owners;
    private int[]? orderSlots, maneuverSlots, moraleSlots, penaltySlots;
    private int uniqueIdState;
    private int uniqueCommanderState;
    private sealed class PositionIndexCache
    {
        internal readonly object Gate = new();
        internal Dictionary<int, int[]>? Cells;
    }
    private PositionIndexCache positionIndexes = new();
    internal object RosterIdentity { get; private set; } = new();
    internal static UnitState? Find(IReadOnlyList<UnitState> units, string? id) => id == null ? null
        : units is FrozenWorldUnits frozen ? (frozen.TryUnit(id, out var unit) ? unit : null)
        : units.FirstOrDefault(u => u.Id == id);
    internal static IEnumerable<UnitState> OwnedBy(IReadOnlyList<UnitState> units, string owner) =>
        units is FrozenWorldUnits frozen ? frozen.OwnerUnits(owner)
        : units.Where(u => u.Owner == owner);
    private IEnumerable<UnitState> OwnerUnits(string owner)
    {
        if (Volatile.Read(ref owners) is not { } index)
        {
            index = Enumerable.Range(0, Count).GroupBy(i => this[i].Owner, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
            Volatile.Write(ref owners, index);
            RuleMetrics.Count("execution.units.ownerIndexSlots", Count);
        }
        foreach (int slot in index.GetValueOrDefault(owner) ?? []) yield return this[slot];
    }
    internal static IEnumerable<UnitState> Grants(IReadOnlyList<UnitState> units, string kind)
    {
        if (units is not FrozenWorldUnits frozen)
            return units.Where(u => kind == "orders" ? u.Orders.Count > 0 : kind == "morale" ? u.OrderMorale.Count > 0
                : kind == "penalty" ? u.LocalPenalty > 0 : u.Maneuvers.Count > 0);
        ref int[]? cache = ref (kind == "orders" ? ref frozen.orderSlots : ref (kind == "morale" ? ref frozen.moraleSlots
            : ref (kind == "penalty" ? ref frozen.penaltySlots : ref frozen.maneuverSlots)));
        var slots = Volatile.Read(ref cache);
        if (slots == null)
        {
            slots = Enumerable.Range(0, frozen.Count).Where(i => kind == "orders" ? frozen[i].Orders.Count > 0
                : kind == "morale" ? frozen[i].OrderMorale.Count > 0 : kind == "penalty" ? frozen[i].LocalPenalty > 0 : frozen[i].Maneuvers.Count > 0).ToArray();
            Volatile.Write(ref cache, slots);
        }
        return slots.Select(i => frozen[i]);
    }
    private FrozenWorldUnits Successor(UnitState[][] nextPages, Dictionary<string, int>? nextPositions,
        IEnumerable<(UnitState Before, UnitState After)> changes)
    {
        Dictionary<int, int[]>? changedPositions = null;
        var next = new FrozenWorldUnits(nextPages, Count, nextPositions) { owners = owners,
            orderSlots = orderSlots, maneuverSlots = maneuverSlots, moraleSlots = moraleSlots, penaltySlots = penaltySlots,
            uniqueIdState = uniqueIdState, uniqueCommanderState = uniqueCommanderState,
            positionIndexes = positionIndexes, RosterIdentity = RosterIdentity };
        foreach (var (old, value) in changes)
        {
            if (old.Owner != value.Owner) next.owners = null;
            if (old.Id != value.Id || old.Owner != value.Owner || !ReferenceEquals(old.Combatant.Profile, value.Combatant.Profile))
                next.RosterIdentity = new();
            if (old.Id != value.Id) next.uniqueIdState = 0;
            if (old.CommanderId != value.CommanderId) next.uniqueCommanderState = 0;
            if (old.Cell != value.Cell)
            {
                if (Volatile.Read(ref positionIndexes.Cells) is { } known && Positions.TryGetValue(old.Id, out int slot) && slot >= 0)
                {
                    changedPositions ??= new(known);
                    var beforeSlots = changedPositions.GetValueOrDefault(old.Cell) ?? Array.Empty<int>();
                    var remaining = beforeSlots.Where(value => value != slot).ToArray();
                    if (remaining.Length == 0) changedPositions.Remove(old.Cell); else changedPositions[old.Cell] = remaining;
                    changedPositions[value.Cell] = (changedPositions.GetValueOrDefault(value.Cell) ?? Array.Empty<int>())
                        .Append(slot).OrderBy(value => value).ToArray();
                    next.positionIndexes = new() { Cells = changedPositions };
                    RuleMetrics.Count("world.units.cellSlotIndexPatchedCells", 2);
                }
                else next.positionIndexes = new();
            }
            if ((old.Orders.Count == 0) != (value.Orders.Count == 0)) next.orderSlots = null;
            if ((old.Maneuvers.Count == 0) != (value.Maneuvers.Count == 0)) next.maneuverSlots = null;
            if ((old.OrderMorale.Count == 0) != (value.OrderMorale.Count == 0)) next.moraleSlots = null;
            if ((old.LocalPenalty == 0) != (value.LocalPenalty == 0)) next.penaltySlots = null;
        }
        return next;
    }
    private sealed class Certificate { internal Proof? Passed; }
    private sealed record Proof(ValidationKey Key);
    internal readonly record struct ValidationKey(bool Eligible, bool OwnerExists, bool OwnerDefeated,
        bool CellExists, bool Active, TerrainBarrier Barrier, bool Air, CommanderRuntime? Commander);
    private static readonly ConditionalWeakTable<UnitState, Certificate> certificates = new();
    public int Count { get; }
    private FrozenWorldUnits(UnitState[][] pages, int count, Dictionary<string, int>? positions = null)
    { this.pages = pages; Count = count; this.positions = positions; }
    private Dictionary<string, int> Positions
    {
        get
        {
            if (Volatile.Read(ref positions) is { } known) return known;
            var built = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int slot = 0; slot < Count; slot++)
                if (!built.TryAdd(this[slot].Id, slot)) built[this[slot].Id] = -1;
            Volatile.Write(ref positions, built); return built;
        }
    }
    internal bool HasUniqueIds
    {
        get
        {
            int known = Volatile.Read(ref uniqueIdState);
            if (known != 0) return known > 0;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            bool valid = true;
            for (int slot = 0; slot < Count; slot++)
                if (string.IsNullOrWhiteSpace(this[slot].Id) || !ids.Add(this[slot].Id)) { valid = false; break; }
            Interlocked.CompareExchange(ref uniqueIdState, valid ? 1 : -1, 0);
            return Volatile.Read(ref uniqueIdState) > 0;
        }
    }
    internal bool HasUniqueCommanderAssignments
    {
        get
        {
            int known = Volatile.Read(ref uniqueCommanderState);
            if (known != 0) return known > 0;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            bool valid = true;
            for (int slot = 0; slot < Count; slot++)
                if (this[slot].CommanderId is { } commander && !ids.Add(commander)) { valid = false; break; }
            Interlocked.CompareExchange(ref uniqueCommanderState, valid ? 1 : -1, 0);
            return Volatile.Read(ref uniqueCommanderState) > 0;
        }
    }
    internal IReadOnlyDictionary<string, int> SlotIndex => Positions;
    internal IReadOnlyDictionary<int, int[]> CellSlotsByCell
    {
        get
        {
            var indexes = positionIndexes;
            if (Volatile.Read(ref indexes.Cells) is { } cached) return cached;
            lock (indexes.Gate)
            {
                if (indexes.Cells != null) return indexes.Cells;
                var slots = new Dictionary<int, List<int>>();
                for (int slot = 0; slot < Count; slot++)
                {
                    int cell = this[slot].Cell;
                    if (!slots.TryGetValue(cell, out var values)) slots.Add(cell, values = new());
                    values.Add(slot);
                }
                indexes.Cells = slots.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
                RuleMetrics.Count("world.units.cellSlotIndexBuilds");
                RuleMetrics.Count("world.units.cellSlotIndexUnits", Count);
                return indexes.Cells;
            }
        }
    }
    internal void ValidateCellOccupants(WorldState world, IReadOnlyDictionary<string, FactionState> factions)
    {
        bool overCapacity = false, opposingCamps = false;
        int checkedCells = 0, skippedUnits = 0;
        foreach (var slots in CellSlotsByCell.Values)
        {
            // Every validated layer has positive capacity. A single unit,
            // including a composite occupying both layers, cannot conflict.
            if (slots.Length < 2) { skippedUnits += slots.Length; continue; }
            checkedCells++;
            int surfaceCount = 0, airCount = 0;
            string? surfaceCamp = null, airCamp = null;
            foreach (int slot in slots)
            {
                var unit = this[slot]; string camp = factions[unit.Owner].Camp;
                foreach (string layer in WorldUnitLayers.Occupies(world, unit.Combatant.Profile))
                {
                    if (layer == "air")
                    {
                        opposingCamps |= airCount > 0 && !StringComparer.Ordinal.Equals(airCamp, camp);
                        airCount++; airCamp = camp;
                    }
                    else
                    {
                        opposingCamps |= surfaceCount > 0 && !StringComparer.Ordinal.Equals(surfaceCamp, camp);
                        surfaceCount++; surfaceCamp = camp;
                    }
                }
            }
            overCapacity |= surfaceCount > WorldUnitLayers.Capacity(world, "surface")
                || airCount > WorldUnitLayers.Capacity(world, "air");
        }
        RuleMetrics.Count("validation.occupants.singleUnitsSkipped", skippedUnits);
        RuleMetrics.Count("validation.occupants.sharedCellsChecked", checkedCells);
        if (overCapacity) throw new RuleViolation("world.capacity", "Configured unit capacity exceeded");
        if (opposingCamps) throw new RuleViolation("world.occupants", "Opposing camps cannot share a cell");
    }
    public UnitState this[int index] => index >= 0 && index < Count ? pages[index / PageSize][index % PageSize]
        : throw new ArgumentOutOfRangeException(nameof(index));
    internal IReadOnlyList<(UnitState Before, UnitState After)> ChangesFrom(FrozenWorldUnits before)
    {
        if (before.Count != Count) throw new InvalidOperationException("Unit membership changed");
        var changes = new List<(UnitState, UnitState)>();
        for (int page = 0; page < pages.Length; page++)
        {
            if (ReferenceEquals(pages[page], before.pages[page])) continue;
            RuleMetrics.Count("ai.roundJob.indexComparedUnitSlots", pages[page].Length);
            for (int slot = 0; slot < pages[page].Length; slot++)
                if (!ReferenceEquals(pages[page][slot], before.pages[page][slot]))
                    changes.Add((before.pages[page][slot], pages[page][slot]));
        }
        return changes;
    }
    internal static UnitState Own(UnitState source)
    {
        if (certificates.TryGetValue(source, out _)) return source;
        var unit = WorldState.CopyUnit(source, freezeNested: true);
        // Even an empty caller-owned List can be filled later. Explicitly own
        // these lists before issuing any certificate about their contents.
        certificates.Add(unit, new());
        RuleMetrics.Count("world.units.recordsOwned");
        return unit;
    }
    internal static bool ReuseValidation(UnitState unit, WorldState world,
        IReadOnlyDictionary<string, FactionState> factions, IReadOnlyDictionary<string, CommanderRuntime> commanders,
        out ValidationKey key)
    {
        key = default;
        // Orders, maneuvers and status sources carry additional world/round
        // dependencies. Keep the existing full path for these units.
        if (!certificates.TryGetValue(unit, out var certificate) || unit.Orders.Count != 0
            || unit.Maneuvers.Count != 0 || unit.Combatant.Statuses.Count != 0) return false;
        bool cellExists = unit.Cell >= 0 && unit.Cell < world.Cells.Count;
        var terrain = cellExists ? world.Cells[unit.Cell].Terrain : null;
        bool ownerExists = factions.TryGetValue(unit.Owner, out var faction);
        var commander = unit.CommanderId == null ? null : commanders.GetValueOrDefault(unit.CommanderId);
        key = new(true, ownerExists, faction?.Defeated == true, cellExists,
            terrain?.Active == true, terrain?.Barrier ?? TerrainBarrier.None,
            WorldUnitLayers.Air(world, unit), commander);
        return Volatile.Read(ref certificate.Passed) is { } passed && passed.Key == key;
    }
    internal static void RememberValidation(UnitState unit, ValidationKey key)
    {
        if (key.Eligible && certificates.TryGetValue(unit, out var certificate))
            Volatile.Write(ref certificate.Passed, new(key));
    }

    internal static IReadOnlyList<UnitState> Copy(IReadOnlyList<UnitState> source)
    {
        if (source is FrozenWorldUnits)
        { RuleMetrics.Count("world.units.pageReuse"); return source; }
        var units = source.Select(Own).ToArray();
        RuleMetrics.Count("world.units.frozenRecords", units.Length);
        var pages = new UnitState[(units.Length + PageSize - 1) / PageSize][];
        for (int i = 0; i < pages.Length; i++)
        {
            pages[i] = new UnitState[Math.Min(PageSize, units.Length - i * PageSize)];
            Array.Copy(units, i * PageSize, pages[i], 0, pages[i].Length);
        }
        return new FrozenWorldUnits(pages, units.Length);
    }
    internal static IReadOnlyList<UnitState> Replace(IReadOnlyList<UnitState> source, string id, UnitState replacement)
    {
        if (source is DetachedUnitSnapshot detached) return DetachedUnitSnapshot.Replace(detached, id, replacement);
        replacement = Own(replacement);
        if (source is not FrozenWorldUnits owned)
            return Array.AsReadOnly(source.Select(u => u.Id == id ? replacement : u).ToArray());
        var pages = (UnitState[][])owned.pages.Clone();
        var positions = owned.Positions;
        if (!positions.TryGetValue(id, out int slot)) return owned;
        if (slot >= 0)
        {
            int page = slot / PageSize;
            pages[page] = (UnitState[])pages[page].Clone();
            pages[page][slot % PageSize] = Own(replacement);
            RuleMetrics.Count("world.units.copiedSlots", pages[page].Length);
            RuleMetrics.Count("ai.roundJob.unitSlotLookup");
            return owned.Successor(pages, replacement.Id == id ? positions : null, [(owned[slot], replacement)]);
        }
        for (int p = 0; p < pages.Length; p++)
        {
            UnitState[]? changed = null;
            for (int i = 0; i < pages[p].Length; i++)
                if (pages[p][i].Id == id)
                {
                    changed ??= (UnitState[])pages[p].Clone();
                    changed[i] = Own(replacement);
                }
            if (changed != null) { pages[p] = changed; RuleMetrics.Count("world.units.copiedSlots", changed.Length); }
        }
        return new FrozenWorldUnits(pages, owned.Count);
    }
    internal static IReadOnlyList<UnitState> ReplaceMany(IReadOnlyList<UnitState> source, IEnumerable<UnitState> replacements)
    {
        var changes = replacements.ToDictionary(u => u.Id, Own, StringComparer.Ordinal);
        if (changes.Count == 0) return source;
        if (source is DetachedUnitSnapshot detached) return DetachedUnitSnapshot.ReplaceMany(detached, changes.Values);
        if (source is not FrozenWorldUnits owned)
            return Array.AsReadOnly(source.Select(u => changes.GetValueOrDefault(u.Id) ?? u).ToArray());
        var pages = (UnitState[][])owned.pages.Clone();
        var copied = new HashSet<int>();
        var pairs = new List<(UnitState, UnitState)>();
        foreach (var pair in changes)
        {
            if (!owned.Positions.TryGetValue(pair.Key, out int slot)) continue;
            if (slot < 0) return Array.AsReadOnly(source.Select(u => changes.GetValueOrDefault(u.Id) ?? u).ToArray());
            int page = slot / PageSize;
            if (copied.Add(page))
            {
                pages[page] = (UnitState[])pages[page].Clone();
                RuleMetrics.Count("world.units.copiedSlots", pages[page].Length);
            }
            pages[page][slot % PageSize] = Own(pair.Value);
            pairs.Add((owned[slot], pair.Value));
        }
        return owned.Successor(pages, owned.Positions, pairs);
    }
    internal bool TryUnit(string id, out UnitState unit)
    {
        if (Positions.TryGetValue(id, out int slot) && slot >= 0) { unit = this[slot]; return true; }
        unit = null!; return false;
    }
    internal static IReadOnlyList<UnitState> Append(IReadOnlyList<UnitState> source, UnitState addition)
    {
        if (source is DetachedUnitSnapshot detached) return DetachedUnitSnapshot.Append(detached, addition);
        var unit = Own(addition);
        if (source is not FrozenWorldUnits owned)
            return Array.AsReadOnly(source.Append(unit).ToArray());
        int page = owned.Count / PageSize, offset = owned.Count % PageSize;
        var pages = new UnitState[page + 1][];
        Array.Copy(owned.pages, pages, owned.pages.Length);
        pages[page] = new UnitState[offset + 1];
        if (offset > 0) Array.Copy(owned.pages[page], pages[page], offset);
        pages[page][offset] = unit;
        RuleMetrics.Count("world.units.appendPageSlots", offset + 1);
        Dictionary<string, int>? positions = null;
        if (Volatile.Read(ref owned.positions) is { } knownPositions)
        {
            positions = new(knownPositions, StringComparer.Ordinal);
            positions[unit.Id] = knownPositions.ContainsKey(unit.Id) ? -1 : owned.Count;
        }
        var next = new FrozenWorldUnits(pages, owned.Count + 1, positions) {
            uniqueIdState = owned.uniqueIdState > 0 && positions != null
                ? string.IsNullOrWhiteSpace(unit.Id) || positions[unit.Id] < 0 ? -1 : 1 : 0,
            uniqueCommanderState = unit.CommanderId == null ? owned.uniqueCommanderState : 0
        };
        if (Volatile.Read(ref owned.positionIndexes.Cells) is { } knownCells)
        {
            var cells = new Dictionary<int, int[]>(knownCells);
            cells[unit.Cell] = (cells.GetValueOrDefault(unit.Cell) ?? Array.Empty<int>()).Append(owned.Count).ToArray();
            next.positionIndexes = new() { Cells = cells };
            RuleMetrics.Count("world.units.cellSlotIndexPatchedCells");
        }
        if (Volatile.Read(ref owned.owners) is { } knownOwners)
        {
            next.owners = new(knownOwners, StringComparer.Ordinal);
            next.owners[unit.Owner] = (knownOwners.GetValueOrDefault(unit.Owner) ?? Array.Empty<int>()).Append(owned.Count).ToArray();
        }
        return next;
    }
    internal static IReadOnlyList<UnitState> Remove(IReadOnlyList<UnitState> source, string id)
    {
        if (source is DetachedUnitSnapshot detached) return DetachedUnitSnapshot.Remove(detached, id);
        if (source is not FrozenWorldUnits owned)
            return source.Where(unit => unit.Id != id).ToArray();
        if (!owned.Positions.TryGetValue(id, out int removed)) return source;
        if (removed < 0) return source.Where(unit => unit.Id != id).ToArray();
        int count = owned.Count - 1;
        var pages = new UnitState[(count + PageSize - 1) / PageSize][];
        int first = removed / PageSize;
        Array.Copy(owned.pages, pages, Math.Min(first, pages.Length));
        for (int page = first; page < pages.Length; page++)
        {
            int start = page * PageSize;
            var values = pages[page] = new UnitState[Math.Min(PageSize, count - start)];
            for (int offset = 0; offset < values.Length; offset++)
            {
                int slot = start + offset;
                values[offset] = owned[slot < removed ? slot : slot + 1];
            }
            RuleMetrics.Count("world.units.removePageSlots", values.Length);
        }
        // Slot indexes shift after deletion; rebuild them lazily on the successor.
        // Existing immutable units retain their validation certificates.
        return new FrozenWorldUnits(pages, count) {
            uniqueIdState = owned.uniqueIdState > 0 ? 1 : 0,
            uniqueCommanderState = owned.uniqueCommanderState > 0 ? 1 : 0
        };
    }
    public IEnumerator<UnitState> GetEnumerator()
    { foreach (var page in pages) foreach (var unit in page) yield return unit; }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

// Copy() owns this backing array and its detached payloads. This marker grants
// no immutable-unit/validation proof and never skips a subsequent Copy().
internal sealed class DetachedUnitSnapshot : IReadOnlyList<UnitState>
{
    private readonly UnitState[] units;
    private readonly WeakReference<DetachedUnitSnapshot>? predecessor;
    private readonly (int Slot, UnitState Before, UnitState After)[]? changed;
    private readonly int priorCount;
    internal DetachedUnitSnapshot(UnitState[] owned) => units = owned;
    private DetachedUnitSnapshot(UnitState[] owned, DetachedUnitSnapshot source,
        (int Slot, UnitState Before, UnitState After)[] changes, int count)
    { units = owned; predecessor = new(source); changed = changes; priorCount = count; }
    public int Count => units.Length;
    public UnitState this[int index] => units[index];
    internal static DetachedUnitSnapshot Replace(DetachedUnitSnapshot source, string id, UnitState replacement)
    {
        int slot = Array.FindIndex(source.units, u => u.Id == id);
        if (slot < 0) return source;
        var values = (UnitState[])source.units.Clone(); values[slot] = WorldState.CopyUnit(replacement);
        return new(values, source, [(slot, source[slot], values[slot])], source.Count);
    }
    internal static DetachedUnitSnapshot ReplaceMany(DetachedUnitSnapshot source, IEnumerable<UnitState> replacements)
    {
        var values = (UnitState[])source.units.Clone(); var deltas = new Dictionary<int, UnitState>();
        foreach (var replacement in replacements)
        {
            int slot = Array.FindIndex(source.units, u => u.Id == replacement.Id);
            if (slot < 0) continue;
            values[slot] = WorldState.CopyUnit(replacement); deltas[slot] = values[slot];
        }
        return deltas.Count == 0 ? source : new(values, source,
            deltas.Select(p => (p.Key, source[p.Key], p.Value)).OrderBy(p => p.Key).ToArray(), source.Count);
    }
    internal bool TryChangesFrom(DetachedUnitSnapshot source, out IReadOnlyList<(UnitState Before, UnitState After)> changes)
    {
        var deltas = new List<(UnitState Before, UnitState After)>();
        DetachedUnitSnapshot cursor = this;
        for (int depth = 0; depth < 32; depth++)
        {
            if (ReferenceEquals(cursor, source))
            {
                deltas.Sort((a, b) => Array.FindIndex(source.units, u => u.Id == a.Before.Id)
                    .CompareTo(Array.FindIndex(source.units, u => u.Id == b.Before.Id)));
                changes = deltas; return true;
            }
            if (cursor.predecessor?.TryGetTarget(out var parent) != true || cursor.changed == null || cursor.priorCount != parent.Count)
                break;
            foreach (var delta in cursor.changed)
            {
                if (delta.Slot >= parent.Count || parent[delta.Slot].Id != delta.Before.Id) { deltas.Clear(); break; }
                int index = deltas.FindIndex(p => p.Before.Id == delta.Before.Id);
                if (index < 0) deltas.Add((parent[delta.Slot], delta.After));
                else deltas[index] = (deltas[index].Before, delta.After);
            }
            if (deltas.Count == 0 && cursor.changed.Length != 0) break;
            cursor = parent;
        }
        changes = Array.Empty<(UnitState, UnitState)>(); return false;
    }
    internal static DetachedUnitSnapshot Append(DetachedUnitSnapshot source, UnitState unit)
    {
        var unitValue = WorldState.CopyUnit(unit);
        return new(source.units.Append(unitValue).ToArray(), source, [], source.Count);
    }
    internal static DetachedUnitSnapshot Remove(DetachedUnitSnapshot source, string id)
    {
        var values = source.units.Where(unit => unit.Id != id).ToArray();
        if (values.Length == source.Count) return source;
        RuleMetrics.Count("world.units.detachedRemovalRetained");
        // Membership changed: no slot delta certificate survives this operation.
        return new(values);
    }
    public IEnumerator<UnitState> GetEnumerator() => ((IEnumerable<UnitState>)units).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
