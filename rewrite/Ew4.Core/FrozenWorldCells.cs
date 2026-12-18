using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Ew4.Core;

// Only this type owns its backing array. A caller's read-only wrapper is not proof.
internal sealed class FrozenWorldCells : IReadOnlyList<CellState>
{
    private sealed class MovementTemplates
    {
        internal readonly object Gate = new();
        internal readonly Dictionary<(bool Air, int AirCost), MovementCell[]> Maps = new();
    }
    private static readonly ConditionalWeakTable<object, MovementTemplates> movementTemplates = new();
    private readonly CellValues cells;
    // The flat input is already owned. Single-site writes replace a 64-cell
    // page and a small page directory; they never materialize the entire map.
    private sealed class CellValues : IEnumerable<CellState>
    {
        private readonly CellState[] original;
        private readonly CellState[]?[]? pages;
        internal int Length => original.Length;
        internal CellState this[int index] => pages?[index / BlockSize] is { } page ? page[index % BlockSize] : original[index];
        internal CellValues(CellState[] owned) => original = owned;
        internal CellValues(CellValues source, int index, CellState value)
        {
            original = source.original;
            pages = source.pages == null ? new CellState[]?[(Length + BlockSize - 1) / BlockSize]
                : (CellState[]?[])source.pages.Clone();
            int block = index / BlockSize, start = block * BlockSize;
            var page = new CellState[Math.Min(BlockSize, Length - start)];
            for (int i = 0; i < page.Length; i++) page[i] = source[start + i];
            page[index % BlockSize] = value; pages[block] = page;
            RuleMetrics.Count("world.cells.sitePageSlotsCopied", page.Length);
            RuleMetrics.Count("world.cells.sitePageMapCellsAvoided", Length);
        }
        internal CellValues(CellValues source, IReadOnlyDictionary<int, string?> ownerChanges)
        {
            original = source.original;
            pages = source.pages == null ? new CellState[]?[(Length + BlockSize - 1) / BlockSize]
                : (CellState[]?[])source.pages.Clone();
            var copied = new Dictionary<int, CellState[]>();
            foreach (var (index, owner) in ownerChanges)
            {
                int block = index / BlockSize;
                if (!copied.TryGetValue(block, out var page))
                {
                    int start = block * BlockSize;
                    page = new CellState[Math.Min(BlockSize, Length - start)];
                    for (int i = 0; i < page.Length; i++) page[i] = source[start + i];
                    copied.Add(block, page); pages[block] = page;
                }
                page[index % BlockSize] = page[index % BlockSize] with { Owner = owner };
            }
            RuleMetrics.Count("world.cells.ownerPagesCopied", copied.Count);
            RuleMetrics.Count("world.cells.ownerPageSlotsCopied", copied.Values.Sum(page => page.Length));
            RuleMetrics.Count("world.cells.ownerMapCellsAvoided", Math.Max(0, Length - copied.Values.Sum(page => page.Length)));
        }
        public IEnumerator<CellState> GetEnumerator()
        { for (int i = 0; i < Length; i++) yield return this[i]; }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
    // Only ownership/site-value writers can retain this exact terrain token.
    internal object TerrainIdentity { get; private set; } = new();
    internal MovementCell[] MovementTemplate(bool air, int airCost)
    {
        var cache = movementTemplates.GetValue(TerrainIdentity, _ => new MovementTemplates());
        lock (cache.Gate)
        {
            var key = (air, air ? airCost : 0);
            if (cache.Maps.TryGetValue(key, out var result))
            { RuleMetrics.Count("navigation.terrainTemplateReuse"); return result; }
            result = new MovementCell[cells.Length];
            for (int i = 0; i < result.Length; i++)
            {
                var terrain = cells[i].Terrain;
                result[i] = air
                    ? terrain with { OccupantCamp = null, Barrier = TerrainBarrier.None, Sea = false,
                        TerrainCost = airCost, MinimumEntryCost = 0, RiverEdges = 0, BridgeEdges = 0, BlockedSeaEdges = 0 }
                    : terrain.OccupantCamp == null ? terrain : terrain with { OccupantCamp = null };
            }
            cache.Maps.Add(key, result);
            RuleMetrics.Count("navigation.terrainTemplateBuilds");
            RuleMetrics.Count("navigation.terrainTemplateCells", result.Length);
            return result;
        }
    }
    // Only the fields read by territory/city/objective conditions. Timers,
    // fire and recruitment counters do not invalidate these queries.
    internal object ScenarioSitesIdentity { get; private set; } = new();
    private readonly Dictionary<string, int> owners;
    private readonly int[] buildings;
    private readonly int[] allBuildings;
    internal IReadOnlyList<int> BuildingCells => allBuildings;
    private readonly Dictionary<string, int[]> ownedBuildings;
    internal IReadOnlyList<int> BuildingsOwnedBy(string owner) => ownedBuildings.TryGetValue(owner, out var sites) ? sites : Array.Empty<int>();
    private readonly int[] extraIncomeCells;
    internal IEnumerable<int> ExtraIncomeOwnedBy(string owner) => extraIncomeCells.Where(i => cells[i].Owner == owner);
    private static bool HasExtraIncome(CellState cell) => cell.BuildingKind == null && cell.IncomeOverride != null;
    private readonly int[] environmentCells;
    internal IReadOnlyList<int> EnvironmentCells => environmentCells;
    private readonly int[] turnCounterCells;
    internal IReadOnlyList<int> TurnCounterCells => turnCounterCells;
    private static bool HasTurnCounters(CellState cell) => cell.BuildingUpgradesThisTurn != 0
        || cell.BuildingRecruitsThisTurn != 0 || cell.BuildingConstructionTurns != 0;
    internal int OwnedCellCount(string owner) => owners.GetValueOrDefault(owner);
    private const int BlockSize = 64;
    private sealed record BuildingRange(string Kind, int Minimum, int Maximum);
    private sealed record BuildingBlock(int Count, BuildingRange[] All, BuildingRange[] Active);
    private readonly BuildingBlock[] buildingBlocks;
    private readonly IReadOnlyDictionary<int, int> buildingBlockSlots;
    private readonly WeakReference<FrozenWorldCells>? predecessor;
    private readonly IReadOnlyList<int>? changed;
    private readonly object indexGate = new();
    private IReadOnlyDictionary<string, IReadOnlyList<int>>? ownedCells;
    private IReadOnlyDictionary<string, IReadOnlyList<int>>? inheritedOwnedCells;
    private (int Cell, string? Before, string? After)[]? indexChanges;
    private volatile StrategicTargetIndex? strategicTargets;
    internal StrategicTargetIndex StrategicTargets(int width, int height)
    {
        lock (indexGate)
            return strategicTargets != null && strategicTargets.Width == width && strategicTargets.Height == height
                ? strategicTargets : strategicTargets = new(width, height, this);
    }
    private FrozenWorldCells(CellState[] owned)
    {
        cells = new(owned);
        var values = CellValueValidation.For(cells.Length);
        owners = new(StringComparer.Ordinal);
        var sites = new List<int>();
        var allSites = new List<int>();
        var environments = new List<int>();
        var counters = new List<int>();
        var extraIncome = new List<int>();
        for (int i = 0; i < cells.Length; i++)
        {
            var cell = cells[i];
            values.Validate(cell, i);
            if (cell.Owner != null) owners[cell.Owner] = owners.GetValueOrDefault(cell.Owner) + 1;
            if (cell.Terrain.Active && cell.BuildingKind != null) sites.Add(i);
            if (cell.BuildingKind != null) allSites.Add(i);
            if (cell.Environment > 0) environments.Add(i);
            if (HasTurnCounters(cell)) counters.Add(i);
            if (HasExtraIncome(cell)) extraIncome.Add(i);
        }
        buildings = sites.ToArray();
        allBuildings = allSites.ToArray();
        ownedBuildings = allBuildings.Where(i => cells[i].Owner != null).GroupBy(i => cells[i].Owner!)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
        environmentCells = environments.ToArray();
        turnCounterCells = counters.ToArray();
        extraIncomeCells = extraIncome.ToArray();
        // Empty blocks have no building-dependent rules to check. Build the
        // valuable block index once, including inactive custom buildings.
        var summaries = Enumerable.Range(0, (cells.Length + BlockSize - 1) / BlockSize)
            .Select(block => (Block: block, Sites: Enumerable.Range(block * BlockSize, Math.Min(BlockSize, cells.Length - block * BlockSize))
                .Select(i => cells[i]).Where(c => c.BuildingKind != null).ToArray()))
            .Where(block => block.Sites.Length > 0)
            .Select(block => (block.Block, Summary: new BuildingBlock(block.Sites.Length, Ranges(block.Sites), Ranges(block.Sites.Where(c => c.Terrain.Active)))))
            .OrderByDescending(block => block.Summary.Count).ToArray();
        buildingBlocks = summaries.Select(block => block.Summary).ToArray();
        buildingBlockSlots = summaries.Select((block, slot) => (block.Block, Slot: slot)).ToDictionary(block => block.Block, block => block.Slot);
        RuleMetrics.Count("validation.buildingBlocks.created", buildingBlocks.Length);
    }
    private static BuildingRange[] Ranges(IEnumerable<CellState> cells) => cells.GroupBy(c => c.BuildingKind!, StringComparer.Ordinal)
        .Select(group => new BuildingRange(group.Key, group.Min(c => c.BuildingLevel), group.Max(c => c.BuildingLevel))).ToArray();
    private FrozenWorldCells(CellState[] owned, FrozenWorldCells source, IEnumerable<int> touched)
    {
        cells = new(owned);
        TerrainIdentity = source.TerrainIdentity;
        owners = new(source.owners, StringComparer.Ordinal);
        buildings = source.buildings;
        allBuildings = source.allBuildings;
        environmentCells = source.environmentCells;
        turnCounterCells = source.turnCounterCells;
        extraIncomeCells = source.extraIncomeCells;
        buildingBlocks = source.buildingBlocks;
        buildingBlockSlots = source.buildingBlockSlots;
        RuleMetrics.Count("validation.buildingBlocks.inherited", buildingBlocks.Length);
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
        ownedBuildings = source.ownedBuildings;
        Dictionary<string, HashSet<int>>? buildingEdits = null;
        HashSet<int> EditBuildingOwner(string owner)
        {
            buildingEdits ??= new(StringComparer.Ordinal);
            if (!buildingEdits.TryGetValue(owner, out var set))
                buildingEdits.Add(owner, set = new(source.ownedBuildings.GetValueOrDefault(owner) ?? Array.Empty<int>()));
            return set;
        }
        foreach (int i in actual)
            if (cells[i].BuildingKind != null)
            {
                if (source[i].Owner is { } old) EditBuildingOwner(old).Remove(i);
                if (cells[i].Owner is { } next) EditBuildingOwner(next).Add(i);
            }
        if (buildingEdits != null)
        {
            ownedBuildings = new(source.ownedBuildings, StringComparer.Ordinal);
            foreach (var pair in buildingEdits)
                if (pair.Value.Count == 0) ownedBuildings.Remove(pair.Key);
                else ownedBuildings[pair.Key] = pair.Value.OrderBy(i => i).ToArray();
        }
        if (source.strategicTargets is { } prepared) strategicTargets = prepared.Successor(source, this, changed);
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
    internal static IReadOnlyList<CellState> ApplyOwnerChanges(IReadOnlyList<CellState> source,
        IReadOnlyDictionary<int, string?> changes)
    {
        if (changes.Count == 0) return source;
        if (source is not FrozenWorldCells frozen)
            return Array.AsReadOnly(source.Select((cell, index) => changes.TryGetValue(index, out var owner)
                ? cell with { Owner = owner } : cell).ToArray());
        foreach (var (index, owner) in changes)
            if (index < 0 || index >= frozen.Count || frozen[index].Owner == owner)
                throw new InvalidOperationException("Invalid sparse ownership change");
        RuleMetrics.Count("world.cells.ownerChangesSubmitted", changes.Count);
        return new FrozenWorldCells(new CellValues(frozen.cells, changes), frozen, changes.Keys.ToArray(), ownershipChanges: true);
    }
    // Private settlement writers own the array and report their actual writes.
    // Terrain and owner stay fixed, so strategic/territory indexes remain exact.
    internal static IReadOnlyList<CellState> TakeSiteValues(CellState[] owned, IReadOnlyList<CellState> source, IReadOnlyList<int> touched)
    {
        if (touched.Count == 0 && source is FrozenWorldCells) return source;
        if (source is not FrozenWorldCells frozen) return new FrozenWorldCells(owned);
        bool buildingsChanged = false;
        foreach (int i in touched)
        {
            var before = source[i]; var after = owned[i];
            if (before.Owner != after.Owner || before.Terrain != after.Terrain)
                throw new InvalidOperationException("Site settlement changed terrain or ownership");
            WorldState.ValidateCellValue(after);
            buildingsChanged |= before.BuildingKind != after.BuildingKind || before.BuildingLevel != after.BuildingLevel;
        }
        var result = buildingsChanged ? new FrozenWorldCells(owned) : new FrozenWorldCells(owned, frozen, touched, true);
        result.TerrainIdentity = frozen.TerrainIdentity;
        result.strategicTargets = frozen.strategicTargets is { } prepared
            && touched.Any(i => source[i].BuildingKind != owned[i].BuildingKind || source[i].Objective != owned[i].Objective)
                ? prepared.Successor(source, result, touched) : frozen.strategicTargets;
        result.ownedCells = frozen.ownedCells;
        result.inheritedOwnedCells = frozen.inheritedOwnedCells;
        result.indexChanges = frozen.indexChanges;
        RuleMetrics.Count("world.cells.siteIndexInherited");
        return result;
    }
    internal static IReadOnlyList<CellState> SetSiteValue(IReadOnlyList<CellState> source, int index, CellState value)
    {
        var old = source[index];
        if (old == value) return source;
        if (PlanningScope.FrozenSnapshots && source is FrozenWorldCells frozen
            && value.Owner == old.Owner && value.Terrain == old.Terrain
            && value.BuildingKind == old.BuildingKind)
        {
            WorldState.ValidateCellValue(value);
            RuleMetrics.Count("world.cells.sitePageWrites");
            return new FrozenWorldCells(new CellValues(frozen.cells, index, value), frozen, new[] { index });
        }
        var owned = source.ToArray(); owned[index] = value;
        RuleMetrics.Count("world.cells.siteFlatWrites");
        return !PlanningScope.FrozenSnapshots ? owned : value.Owner == old.Owner && value.Terrain == old.Terrain
            ? TakeSiteValues(owned, source, new[] { index }) : new FrozenWorldCells(owned);
    }
    private FrozenWorldCells(CellState[] owned, FrozenWorldCells source, IReadOnlyList<int> touched, bool siteValues)
        : this(new CellValues(owned), source, touched) { }
    private FrozenWorldCells(CellValues owned, FrozenWorldCells source, IReadOnlyList<int> touched, bool ownershipChanges = false)
    {
        ScenarioSitesIdentity = touched.Any(i => source[i].Owner != owned[i].Owner
            || source[i].BuildingKind != owned[i].BuildingKind || source[i].Objective != owned[i].Objective
            || source[i].BuildingLevel != owned[i].BuildingLevel
            || source[i].Terrain != owned[i].Terrain) ? new() : source.ScenarioSitesIdentity;
        cells = owned; owners = ownershipChanges ? new(source.owners, StringComparer.Ordinal) : source.owners;
        buildings = source.buildings; allBuildings = source.allBuildings;
        ownedBuildings = source.ownedBuildings; buildingBlocks = source.buildingBlocks;
        buildingBlockSlots = source.buildingBlockSlots;
        // Most writes only change a timer or level. Keep the sparse index unless
        // a cell actually enters/leaves the set; never rescan the map here.
        environmentCells = source.environmentCells;
        turnCounterCells = source.turnCounterCells;
        extraIncomeCells = source.extraIncomeCells;
        HashSet<int>? environments = null;
        HashSet<int>? counters = null;
        HashSet<int>? extraIncome = null;
        var actualOwners = new List<int>();
        HashSet<int>? changedBuildingBlocks = null;
        foreach (int i in touched)
        {
            if (source[i].BuildingLevel != owned[i].BuildingLevel)
                (changedBuildingBlocks ??= new()).Add(i / BlockSize);
            if (ownershipChanges)
            {
                var beforeOwner = source[i].Owner; var afterOwner = owned[i].Owner;
                if (source[i] != (owned[i] with { Owner = beforeOwner }))
                    throw new InvalidOperationException("Sparse ownership update changed non-owner cell data");
                if (beforeOwner != afterOwner)
                {
                    actualOwners.Add(i);
                    if (beforeOwner is { } previous && --owners[previous] == 0) owners.Remove(previous);
                    if (afterOwner is { } next) owners[next] = owners.GetValueOrDefault(next) + 1;
                }
            }
            if ((source[i].Environment > 0) != (owned[i].Environment > 0))
            {
                environments ??= new(source.environmentCells);
                if (owned[i].Environment > 0) environments.Add(i); else environments.Remove(i);
            }
            if (HasTurnCounters(source[i]) != HasTurnCounters(owned[i]))
            {
                counters ??= new(source.turnCounterCells);
                if (HasTurnCounters(owned[i])) counters.Add(i); else counters.Remove(i);
            }
            if (HasExtraIncome(source[i]) != HasExtraIncome(owned[i]))
            {
                extraIncome ??= new(source.extraIncomeCells);
                if (HasExtraIncome(owned[i])) extraIncome.Add(i); else extraIncome.Remove(i);
            }
        }
        if (ownershipChanges && actualOwners.Count != touched.Count)
            throw new InvalidOperationException("Sparse ownership update contained an unchanged or duplicate tile");
        if (environments != null) environmentCells = environments.OrderBy(i => i).ToArray();
        if (counters != null) turnCounterCells = counters.OrderBy(i => i).ToArray();
        if (extraIncome != null) extraIncomeCells = extraIncome.OrderBy(i => i).ToArray();
        if (changedBuildingBlocks != null)
        {
            buildingBlocks = (BuildingBlock[])source.buildingBlocks.Clone();
            foreach (int block in changedBuildingBlocks)
            {
                if (!buildingBlockSlots.TryGetValue(block, out int slot)) continue;
                var sites = Enumerable.Range(block * BlockSize, Math.Min(BlockSize, cells.Length - block * BlockSize))
                    .Select(i => cells[i]).Where(site => site.BuildingKind != null).ToArray();
                buildingBlocks[slot] = new(sites.Length, Ranges(sites), Ranges(sites.Where(site => site.Terrain.Active)));
                RuleMetrics.Count("validation.buildingBlocks.levelPatched");
            }
        }
        predecessor = new(source); changed = Array.AsReadOnly(touched.ToArray());
        TerrainIdentity = source.TerrainIdentity;
        if (ownershipChanges)
        {
            Dictionary<string, HashSet<int>>? edits = null;
            HashSet<int> Edit(string owner)
            {
                edits ??= new(StringComparer.Ordinal);
                if (!edits.TryGetValue(owner, out var set))
                    edits.Add(owner, set = new(source.ownedBuildings.GetValueOrDefault(owner) ?? Array.Empty<int>()));
                return set;
            }
            foreach (int i in actualOwners)
                if (owned[i].BuildingKind != null)
                {
                    if (source[i].Owner is { } beforeOwner) Edit(beforeOwner).Remove(i);
                    if (owned[i].Owner is { } afterOwner) Edit(afterOwner).Add(i);
                }
            if (edits != null)
            {
                ownedBuildings = new(source.ownedBuildings, StringComparer.Ordinal);
                foreach (var (owner, set) in edits)
                    if (set.Count == 0) ownedBuildings.Remove(owner);
                    else ownedBuildings[owner] = set.OrderBy(i => i).ToArray();
            }
            if (source.ownedCells != null)
            {
                inheritedOwnedCells = source.ownedCells;
                indexChanges = actualOwners.Select(i => (i, source[i].Owner, owned[i].Owner)).ToArray();
            }
        }
        strategicTargets = source.strategicTargets is { } prepared
            && touched.Any(i => source[i].BuildingKind != owned[i].BuildingKind || source[i].Objective != owned[i].Objective)
                ? prepared.Successor(source, this, touched) : source.strategicTargets;
        if (!ownershipChanges)
        {
            ownedCells = source.ownedCells; inheritedOwnedCells = source.inheritedOwnedCells; indexChanges = source.indexChanges;
        }
        RuleMetrics.Count("world.cells.inheritedValues", cells.Length);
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
            foreach (var block in buildingBlocks)
                foreach (var range in block.Active)
                {
                    RuleMetrics.Count("validation.capacityRanges.checked");
                    if (world.ArmyCapacity.Buildings.TryGetValue(range.Kind, out var levels)
                        && (range.Minimum < 0 || range.Maximum >= levels.Length))
                        throw new RuleViolation("army.capacity_level", "Missing army capacity for " + range.Kind + " level " + range.Maximum);
                }
    }
    internal void ValidateConstruction(ModConstructionRules rules)
    {
        RuleMetrics.Count("validation.construction.indexedCalls");
        RuleMetrics.Count("validation.construction.emptyCellsSkipped", cells.Length - buildingBlocks.Sum(block => block.Count));
        RuleMetrics.Count("validation.construction.emptyBlocksSkipped", (cells.Length + BlockSize - 1) / BlockSize - buildingBlocks.Length);
        foreach (var block in buildingBlocks)
            foreach (var range in block.All)
            {
                RuleMetrics.Count("validation.construction.rangesChecked");
                // Read current definitions on every call: caller-owned rules
                // can change in place without replacing the configuration.
                if (rules.Buildings.TryGetValue(range.Kind, out var building)
                    && (range.Minimum < 1 || range.Maximum > building.Levels.Count))
                    throw new RuleViolation("construction.level", "Custom building level is outside its definition");
            }
    }
    internal IEnumerable<CellState> ActiveBuildings => buildings.Select(index => cells[index]);
    public int Count => cells.Length;
    public CellState this[int index] => cells[index];
    public IEnumerator<CellState> GetEnumerator() => ((IEnumerable<CellState>)cells).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
