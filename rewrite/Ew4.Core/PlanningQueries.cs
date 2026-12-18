using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Ew4.Core;

// Queries belong to one world or its RNG-only projection. The host may retain
// them only for a task's detached world; rule-derived facts remain slice-local.
internal sealed class PlanningQueries(WorldState state)
{
    private WorldState World => state;
    internal bool Supported { get; } = PlanningScope.CanQueryWorld(state);
    private bool ready;
    internal bool Ready => ready;
    private Dictionary<(string, string), string>? diplomacy;
    internal string? Relation(string first, string second)
    {
        diplomacy ??= state.DiplomaticRelations.ToDictionary(pair => (pair.First, pair.Second), pair => pair.Relation);
        return diplomacy.GetValueOrDefault(string.CompareOrdinal(first, second) < 0 ? (first, second) : (second, first));
    }
    private object? readEpoch;
    internal void ValidateReadSource()
    {
        var epoch = PlanningScope.QueryRulesEpoch;
        if (ready && ReferenceEquals(readEpoch, epoch)) { RuleMetrics.Count("planning.readValidationReuse"); return; }
        WorldActions.Ready(state, state.Revision);
        ready = true;
        readEpoch = epoch;
    }
    private Dictionary<string, FactionState>? factions;
    private Dictionary<int, UnitState[]>? occupants;
    private Dictionary<int, UnitState[]>? orderedOccupants;
    private Dictionary<string, UnitState>? units;
    private Dictionary<string, IReadOnlyList<UnitState>>? ownedUnits;
    private Dictionary<string, IReadOnlyList<UnitState>>? aiGroupUnits;
    private Dictionary<string, CommanderRuntime>? commanders;
    private Dictionary<string, int>? unitOrder;
    internal bool HasNearbyIndexes => occupants != null && unitOrder != null;
    private Dictionary<string, IReadOnlyList<int>>? targets;
    private Dictionary<string, (string[] Layers, Dictionary<int, UnitState[]> Cells)>? layeredOccupants;
    private Dictionary<WorldAiRules, HashSet<int>> hostileCells = new(ReferenceComparer<WorldAiRules>.Instance);
    internal void InheritHostilePositions(PlanningQueries source) => hostileCells = source.hostileCells;
    internal void ImportIndexes(PlanningQueries source)
    {
        factions ??= source.factions; units ??= source.units; occupants ??= source.occupants;
        orderedOccupants ??= source.orderedOccupants; ownedUnits ??= source.ownedUnits; aiGroupUnits ??= source.aiGroupUnits;
        unitOrder ??= source.unitOrder; targets ??= source.targets; ownedCells ??= source.ownedCells;
        if (layeredOccupants == null && source.layeredOccupants != null)
            layeredOccupants = new(source.layeredOccupants, StringComparer.Ordinal);
        foreach (var pair in source.layeredMovement) layeredMovement.TryAdd(pair.Key, pair.Value);
        foreach (var pair in source.inheritedMovement)
            if (!layeredMovement.ContainsKey(pair.Key)) inheritedMovement.TryAdd(pair.Key, pair.Value);
        foreach (var pair in source.movementPartners) movementPartners.TryAdd(pair.Key, pair.Value);
        foreach (var pair in source.movementSignatures) movementSignatures.TryAdd(pair.Key, pair.Value);
        diplomacy ??= source.diplomacy;
        // ImportIndexes is used for the exact detached target, after Successor
        // has checked its write provenance. Keep the sealed summary lineage
        // across this alias instead of rebuilding every derived fact again.
        if (!ReferenceEquals(source, this) && ReferenceEquals(source.World, state) && ai.Count == 0
            && ReferenceEquals(source.rulesEpoch, PlanningScope.QueryRulesEpoch))
        {
            rulesEpoch = source.rulesEpoch;
            foreach (var pair in source.ai)
            {
                pair.Value.Seal();
                ai.Add(pair.Key, new AiQueries(pair.Value, null));
            }
        }
    }
    internal void PrepareWorkerEpoch(object epoch)
    {
        ready = true; readEpoch = epoch;
        // SeedWorkerQueries receives facts already prepared for this exact
        // immutable world and these rule objects. Rebind their ownership epoch
        // with the read proof; otherwise the first Ai() call clears the fork.
        rulesEpoch = epoch;
    }
    internal bool HasHostileInRange(HexMap map, int center, int radius, WorldAiRules rules)
    {
        if (!hostileCells.TryGetValue(rules, out var cells))
        {
            cells = state.Units.Where(unit => WorldDiplomacy.Hostile(state, state.ActiveFaction, unit.Owner, rules.NeutralCamps))
                .Select(unit => unit.Cell).ToHashSet();
            hostileCells.Add(rules, cells); RuleMetrics.Count("ai.roundJob.hostilePositionScannedUnits", state.Units.Count);
        }
        else RuleMetrics.Count("ai.roundJob.hostilePositionReuse");
        return map.Within(center, radius, true).Any(cells.Contains);
    }
    private IReadOnlyDictionary<string, IReadOnlyList<int>>? ownedCells;
    internal IReadOnlyDictionary<string, IReadOnlyList<int>> OwnedCells => ownedCells ??=
        state.Cells is FrozenWorldCells frozen ? frozen.OwnedCells
        : state.Cells.Select((cell, index) => (cell.Owner, index)).Where(pair => pair.Owner != null)
            .GroupBy(pair => pair.Owner!).ToDictionary(group => group.Key,
                group => (IReadOnlyList<int>)group.Select(pair => pair.index).ToArray(), StringComparer.Ordinal);
    private JurisdictionQueries? jurisdictions;
    private readonly Dictionary<string, (MovementCell[] Cells, string Camp)> movement = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Owner, int Layers, int AirCost), (MovementCell[] Cells, string Camp)> layeredMovement = new();
    private sealed record MovementEdits(int[] Cells, MovementEdits? Previous, int Depth);
    private sealed record MovementSeed(MovementCell[] Cells, string Camp, MovementEdits? Edits);
    private readonly Dictionary<(string Owner, int Layers, int AirCost), MovementSeed> inheritedMovement = new();
    private Dictionary<string, string> movementPartners = new(StringComparer.Ordinal);
    private Dictionary<string, string> movementSignatures = new(StringComparer.Ordinal);
    private readonly Dictionary<WorldAiRules, AiQueries> ai = new(ReferenceComparer<WorldAiRules>.Instance);
    private object? rulesEpoch;
    internal PlanningQueries CandidateWorkerFork(UnitState unit, WorldAiRules rules)
    {
        // Freeze common facts before dispatch. A worker gets references to these
        // fully built read-only dictionaries and fresh mutable scoring/query caches.
        _ = Factions; _ = Units; _ = Occupants; _ = OrderedOccupants; _ = OwnedUnits; _ = OwnedCells;
        if (RoundPlanningContext.Current?.SharedNavigationReads.IndexedTargets != true) _ = Targets;
        _ = WorldUnitLayers.Enabled(state) ? LayeredMovement(unit) : Movement(unit.Owner);
        if (WorldUnitLayers.Enabled(state)) _ = LayeredOccupants(unit.Combatant.Profile);
        if (!hostileCells.ContainsKey(rules))
            _ = HasHostileInRange(new HexMap(state.Width, state.Height), unit.Cell, 0, rules);
        var fork = new PlanningQueries(state)
        {
            ready = ready, readEpoch = readEpoch,
            factions = factions, units = units, occupants = occupants, orderedOccupants = orderedOccupants,
            ownedUnits = ownedUnits, aiGroupUnits = aiGroupUnits, unitOrder = unitOrder, targets = targets, ownedCells = ownedCells,
            diplomacy = diplomacy,
            layeredOccupants = layeredOccupants == null ? null : new(layeredOccupants, StringComparer.Ordinal),
            movementPartners = new(movementPartners, StringComparer.Ordinal),
            movementSignatures = new(movementSignatures, StringComparer.Ordinal)
        };
        foreach (var pair in movement) fork.movement.Add(pair.Key, pair.Value);
        foreach (var pair in layeredMovement) fork.layeredMovement.Add(pair.Key, pair.Value);
        foreach (var pair in inheritedMovement) fork.inheritedMovement.Add(pair.Key, pair.Value);
        foreach (var pair in hostileCells) fork.hostileCells.Add(pair.Key, pair.Value);
        foreach (var pair in ai)
        {
            var cache = pair.Value.WorkerCache();
            foreach (var item in pair.Value.Units) cache.Units.Add(item.Key, item.Value);
            foreach (var item in pair.Value.Sites) cache.Sites.Add(item.Key, item.Value);
            foreach (var item in pair.Value.Goals) cache.Goals.Add(item.Key, item.Value);
            foreach (var item in pair.Value.LayerGoals) cache.LayerGoals.Add(item.Key, item.Value);
            fork.ai.Add(pair.Key, cache);
            RuleMetrics.Count("ai.roundJob.candidateSharedScoringEntries", cache.Units.Count + cache.Sites.Count + cache.Goals.Count);
        }
        RuleMetrics.Count("ai.roundJob.candidateSharedReadIndexForks");
        // Count directory entries only. Summing every bucket here would itself
        // rescan all units/goals once per parallel candidate task.
        RuleMetrics.Count("ai.roundJob.candidateSharedReadIndexEntries", (units?.Count ?? 0)
            + (occupants?.Count ?? 0) + (ownedUnits?.Count ?? 0) + (targets?.Count ?? 0));
        return fork;
    }
    internal void ShareHostilePositionsFrom(PlanningQueries source)
    {
        hostileCells = new(source.hostileCells, ReferenceComparer<WorldAiRules>.Instance);
    }
    internal PlanningQueries Successor(WorldState next, WorldWriteJournal.Changes? changes = null)
    {
        var result = new PlanningQueries(next);
        if (CopiedConfigurationIdentity.Same(state.DiplomaticRelations, next.DiplomaticRelations)) result.diplomacy = diplomacy;
        if (ReferenceEquals(state.Cells, next.Cells)) result.ownedCells = ownedCells;
        if (factions != null)
            result.factions = ReferenceEquals(state.Factions, next.Factions) ? factions
                : next.Factions.ToDictionary(faction => faction.Id, StringComparer.Ordinal);
        if (commanders != null && ReferenceEquals(state.Commanders, next.Commanders)) result.commanders = commanders;
        if (ReferenceEquals(state.Units, next.Units))
        {
            result.units = units; result.occupants = occupants; result.orderedOccupants = orderedOccupants;
            result.ownedUnits = ownedUnits; result.unitOrder = unitOrder;
            if (layeredOccupants != null && ReferenceEquals(state.UnitLayers, next.UnitLayers))
                result.layeredOccupants = new(layeredOccupants, StringComparer.Ordinal);
            if (ReferenceEquals(state.Factions, next.Factions)) result.aiGroupUnits = aiGroupUnits;
            else if (aiGroupUnits != null && SameAiGroupAssignments(state, next))
                result.aiGroupUnits = new(aiGroupUnits, StringComparer.Ordinal);
            else if (aiGroupUnits != null) result.aiGroupUnits = BuildAiGroupUnits(next);
            if (ReferenceEquals(state.Cells, next.Cells)) result.targets = targets;
        }
        else if (units != null || occupants != null || ownedUnits != null || aiGroupUnits != null || layeredOccupants != null)
        {
            var before = Units;
            Dictionary<string, UnitState> after;
            string[] changed;
            bool stableSlots;
            if (changes?.Known == true && state.Units is FrozenWorldUnits && next.Units is FrozenWorldUnits)
            {
                after = new(before, StringComparer.Ordinal);
                foreach (var pair in changes.Units) after[pair.Key] = pair.Value.After;
                foreach (var unit in changes.Added) after.Add(unit.Id, unit);
                changed = changes.Units.Keys.Concat(changes.Added.Select(unit => unit.Id)).ToArray(); stableSlots = true;
                if (changes.Added.Count > 0 && next.Units is FrozenWorldUnits appended)
                    result.unitOrder = new Dictionary<string, int>(appended.SlotIndex, StringComparer.Ordinal);
            }
            else if (state.Units is FrozenWorldUnits oldUnits && next.Units is FrozenWorldUnits newUnits && oldUnits.Count == newUnits.Count)
            {
                var delta = newUnits.ChangesFrom(oldUnits);
                stableSlots = delta.All(pair => pair.Before.Id == pair.After.Id);
                after = new(before, StringComparer.Ordinal);
                foreach (var pair in delta) after.Remove(pair.Before.Id);
                foreach (var pair in delta) after[pair.After.Id] = pair.After;
                changed = delta.SelectMany(pair => new[] { pair.Before.Id, pair.After.Id }).Distinct(StringComparer.Ordinal).ToArray();
            }
            else
            {
                RuleMetrics.Count("ai.roundJob.indexComparedUnitSlots", next.Units.Count);
                after = next.Units.ToDictionary(unit => unit.Id, StringComparer.Ordinal);
                changed = after.Values.Where(unit => !before.TryGetValue(unit.Id, out var previous) || previous != unit)
                    .Select(unit => unit.Id).Concat(before.Keys.Where(id => !after.ContainsKey(id))).ToArray();
                stableSlots = state.Units.Select(unit => unit.Id).SequenceEqual(next.Units.Select(unit => unit.Id));
            }
            result.units = after;
            if (occupants != null)
            {
                result.occupants = new(occupants);
                var affected = changed.SelectMany(id => new[] { before.GetValueOrDefault(id)?.Cell, after.GetValueOrDefault(id)?.Cell })
                    .Where(cell => cell != null).Select(cell => cell!.Value).ToHashSet();
                if (stableSlots)
                {
                    if (result.unitOrder == null)
                    {
                        unitOrder ??= state.Units.Select((unit, index) => (unit.Id, index))
                            .ToDictionary(pair => pair.Id, pair => pair.index, StringComparer.Ordinal);
                        result.unitOrder = unitOrder;
                    }
                    var changedIds = changed.ToHashSet(StringComparer.Ordinal);
                    foreach (int cell in affected)
                    {
                        var local = (occupants.GetValueOrDefault(cell) ?? []).Where(unit => !changedIds.Contains(unit.Id))
                            .Concat(changed.Where(after.ContainsKey).Select(id => after[id]).Where(unit => unit.Cell == cell))
                            .OrderBy(unit => result.unitOrder![unit.Id]).ToArray();
                        if (local.Length == 0) result.occupants.Remove(cell); else result.occupants[cell] = local;
                    }
                }
                else
                {
                    result.occupants = next.Units.GroupBy(unit => unit.Cell).ToDictionary(group => group.Key, group => group.ToArray());
                    RuleMetrics.Count("ai.roundJob.indexMembershipRebuilds");
                }
                RuleMetrics.Count("ai.roundJob.indexOccupantCells", affected.Count);
            }
            if (layeredOccupants != null && ReferenceEquals(state.UnitLayers, next.UnitLayers))
            {
                result.layeredOccupants = new(StringComparer.Ordinal);
                foreach (var (key, entry) in layeredOccupants)
                {
                    var layerSet = entry.Layers.ToHashSet(StringComparer.Ordinal);
                    if (!stableSlots)
                    {
                        result.layeredOccupants.Add(key, (entry.Layers, BuildLayerOccupants(next, layerSet)));
                        RuleMetrics.Count("ai.layers.occupancyIndexRebuilds");
                        RuleMetrics.Count("ai.layers.occupancyIndexUnitsScanned", next.Units.Count);
                        continue;
                    }
                    var nextCells = new Dictionary<int, UnitState[]>(entry.Cells);
                    var changedIds = changed.ToHashSet(StringComparer.Ordinal);
                    var affected = changed.SelectMany(id => new[] { before.GetValueOrDefault(id), after.GetValueOrDefault(id) })
                        .Where(unit => unit != null && WorldUnitLayers.Occupies(state, unit.Combatant.Profile).Any(layerSet.Contains))
                        .Select(unit => unit!.Cell).Distinct().ToArray();
                    if (affected.Length > 0 && result.unitOrder == null)
                    {
                        unitOrder ??= state.Units.Select((unit, index) => (unit.Id, index))
                            .ToDictionary(pair => pair.Id, pair => pair.index, StringComparer.Ordinal);
                        result.unitOrder ??= unitOrder;
                    }
                    foreach (int cell in affected)
                    {
                        var local = (entry.Cells.GetValueOrDefault(cell) ?? []).Where(unit => !changedIds.Contains(unit.Id))
                            .Concat(changed.Where(after.ContainsKey).Select(id => after[id])
                                .Where(unit => unit.Cell == cell && WorldUnitLayers.Occupies(next, unit.Combatant.Profile).Any(layerSet.Contains)))
                            .OrderBy(unit => result.unitOrder![unit.Id]).ToArray();
                        if (local.Length == 0) nextCells.Remove(cell); else nextCells[cell] = local;
                    }
                    result.layeredOccupants.Add(key, (entry.Layers, nextCells));
                }
                RuleMetrics.Count("ai.layers.occupancyIndexSuccessors", layeredOccupants.Count);
            }
            if (ownedUnits != null)
            {
                result.ownedUnits = new(ownedUnits, StringComparer.Ordinal);
                var affected = changed.SelectMany(id => new[] { before.GetValueOrDefault(id)?.Owner, after.GetValueOrDefault(id)?.Owner })
                    .Where(owner => owner != null).Select(owner => owner!).ToHashSet(StringComparer.Ordinal);
                var changedIds = changed.ToHashSet(StringComparer.Ordinal);
                foreach (string owner in affected)
                    result.ownedUnits[owner] = (ownedUnits.GetValueOrDefault(owner) ?? []).Where(unit => !changedIds.Contains(unit.Id))
                        .Concat(changed.Where(after.ContainsKey).Select(id => after[id]).Where(unit => unit.Owner == owner))
                        .OrderBy(unit => unit.Cell).ThenBy(unit => unit.Id, StringComparer.Ordinal).ToArray();
            }
            if (aiGroupUnits != null && !SameAiGroupAssignments(state, next))
                result.aiGroupUnits = BuildAiGroupUnits(next);
            if (aiGroupUnits != null && result.aiGroupUnits == null)
            {
                result.aiGroupUnits = new(aiGroupUnits, StringComparer.Ordinal);
                var changedIds = changed.ToHashSet(StringComparer.Ordinal);
                var beforeGroups = state.Factions.ToDictionary(faction => faction.Id, faction => faction.AiGroupId ?? faction.Id, StringComparer.Ordinal);
                var afterGroups = next.Factions.ToDictionary(faction => faction.Id, faction => faction.AiGroupId ?? faction.Id, StringComparer.Ordinal);
                var affectedGroups = changed.SelectMany(id => new[] { before.GetValueOrDefault(id)?.Owner, after.GetValueOrDefault(id)?.Owner })
                    .Where(owner => owner != null)
                    .Select(owner => afterGroups.GetValueOrDefault(owner!) ?? beforeGroups.GetValueOrDefault(owner!))
                    .Where(group => group != null).Select(group => group!).Distinct(StringComparer.Ordinal);
                foreach (string group in affectedGroups)
                    result.aiGroupUnits[group] = (aiGroupUnits.GetValueOrDefault(group) ?? []).Where(unit => !changedIds.Contains(unit.Id))
                        .Concat(changed.Where(after.ContainsKey).Select(id => after[id])
                            .Where(unit => afterGroups.GetValueOrDefault(unit.Owner) == group))
                        .OrderBy(unit => unit.Cell).ThenBy(unit => unit.Id, StringComparer.Ordinal).ToArray();
            }
            RuleMetrics.Count("ai.roundJob.indexChangedUnits", changed.Length);
            if (ReferenceEquals(state.Cells, next.Cells) && changed.All(id => before.TryGetValue(id, out var oldUnit)
                && after.TryGetValue(id, out var newUnit) && oldUnit.Cell == newUnit.Cell && oldUnit.Owner == newUnit.Owner))
                result.targets = targets;
        }
        InheritMovementMaps(result, next, changes);
        InheritAiFacts(result, next, changes);
        RuleMetrics.Count("ai.roundJob.indexSuccessors");
        return result;
    }
    private void InheritAiFacts(PlanningQueries result, WorldState next, WorldWriteJournal.Changes? changes)
    {
        if (ai.Count == 0 || changes is { Known: false }
            || changes == null && (!ReferenceEquals(state.Units, next.Units) || !ReferenceEquals(state.Cells, next.Cells))
            || !ReferenceEquals(rulesEpoch, PlanningScope.QueryRulesEpoch)
            || state.Units is not FrozenWorldUnits || next.Units is not FrozenWorldUnits
            || state.Cells is not FrozenWorldCells oldCells || next.Cells is not FrozenWorldCells newCells
            || !ReferenceEquals(oldCells.TerrainIdentity, newCells.TerrainIdentity)
            || !CopiedConfigurationIdentity.Same(state.UnitLayers, next.UnitLayers)
            || state.ActiveFaction != next.ActiveFaction || state.Round != next.Round || state.Phase != next.Phase)
            return;
        // These facts read only the queried site and its occupants. Changed
        // terrain/layer rules take the fallback above; no radius/world scan is
        // needed to invalidate a site's location/strength summary.
        HashSet<int>? invalid = null;
        if (changes != null)
        {
            invalid = new(changes.Cells);
            foreach (var delta in changes.Units.Values) { invalid.Add(delta.Before.Cell); invalid.Add(delta.After.Cell); }
            foreach (var added in changes.Added) invalid.Add(added.Cell);
        }
        bool humanChanged = !ReferenceEquals(state.Factions, next.Factions)
            && (state.Factions.Count != next.Factions.Count || state.Factions.Any(f =>
                !result.Factions.TryGetValue(f.Id, out var other) || f.Human != other.Human));
        if (humanChanged) return;
        result.rulesEpoch = rulesEpoch;
        foreach (var pair in ai)
        {
            pair.Value.Seal();
            result.ai.Add(pair.Key, new AiQueries(pair.Value, invalid));
        }
        RuleMetrics.Count("ai.facts.inheritedScopes");
        RuleMetrics.Count("ai.facts.invalidatedCells", invalid?.Count ?? 0);
    }
    private void InheritMovementMaps(PlanningQueries result, WorldState next, WorldWriteJournal.Changes? changes)
    {
        if (layeredMovement.Count + inheritedMovement.Count == 0
            || state.Width != next.Width || state.Height != next.Height
            || state.Cells is not FrozenWorldCells oldCells || next.Cells is not FrozenWorldCells newCells
            || !ReferenceEquals(oldCells.TerrainIdentity, newCells.TerrainIdentity)
            || !CopiedConfigurationIdentity.Same(state.UnitLayers, next.UnitLayers)
            || !CopiedConfigurationIdentity.Same(state.DiplomaticRelations, next.DiplomaticRelations)
            || state.Factions.Count != next.Factions.Count
            || changes is { Known: false }
            || changes == null && !ReferenceEquals(state.Units, next.Units)) return;
        var factions = result.Factions;
        if (state.Factions.Any(faction => !factions.TryGetValue(faction.Id, out var other) || faction.Camp != other.Camp)) return;
        var cells = changes?.Units.Values.Where(delta => delta.Before.Cell != delta.After.Cell
                || delta.Before.Owner != delta.After.Owner || !ReferenceEquals(delta.Before.Combatant.Profile, delta.After.Combatant.Profile))
            .SelectMany(delta => new[] { delta.Before.Cell, delta.After.Cell }).Distinct().ToArray() ?? Array.Empty<int>();
        // Retain a bounded set of map variants and short immutable edit chains.
        // Only a requested variant pays for an array copy and local patching.
        foreach (var key in layeredMovement.Keys.Concat(inheritedMovement.Keys).Distinct().Take(8))
        {
            var seed = layeredMovement.TryGetValue(key, out var prepared) ? new MovementSeed(prepared.Cells, prepared.Camp, null)
                : inheritedMovement[key];
            if (cells.Length > 0)
            {
                if (seed.Edits?.Depth >= 32) continue;
                seed = seed with { Edits = new(cells, seed.Edits, (seed.Edits?.Depth ?? 0) + 1) };
            }
            result.inheritedMovement.Add(key, seed);
        }
        result.movementPartners = new(movementPartners, StringComparer.Ordinal);
        result.movementSignatures = new(movementSignatures, StringComparer.Ordinal);
    }
    internal Dictionary<string, FactionState> Factions => factions ??= state.Factions.ToDictionary(f => f.Id, StringComparer.Ordinal);
    internal void ShareDiplomacyFrom(PlanningQueries source) => diplomacy = source.diplomacy;
    internal Dictionary<int, UnitState[]> Occupants => occupants ??= state.Units.GroupBy(u => u.Cell).ToDictionary(g => g.Key, g => g.ToArray());
    internal Dictionary<int, UnitState[]> OrderedOccupants => orderedOccupants ??= Occupants.ToDictionary(p => p.Key,
        p => p.Value.Length < 2 ? p.Value : p.Value.OrderBy(u => u.Id, StringComparer.Ordinal).ToArray());
    internal Dictionary<string, UnitState> Units => units ??= state.Units.ToDictionary(u => u.Id, StringComparer.Ordinal);
    private static string LayerKey(IEnumerable<string> layers) => string.Concat(layers.Distinct(StringComparer.Ordinal)
        .OrderBy(layer => layer, StringComparer.Ordinal).Select(layer => layer.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + layer));
    private static Dictionary<int, UnitState[]> BuildLayerOccupants(WorldState world, HashSet<string> layers) => world.Units
        .Where(unit => WorldUnitLayers.Occupies(world, unit.Combatant.Profile).Any(layers.Contains))
        .GroupBy(unit => unit.Cell).ToDictionary(group => group.Key, group => group.ToArray());
    internal Dictionary<int, UnitState[]> LayeredOccupants(UnitProfile profile)
    {
        var layers = WorldUnitLayers.Occupies(state, profile).Distinct(StringComparer.Ordinal)
            .OrderBy(layer => layer, StringComparer.Ordinal).ToArray();
        string key = LayerKey(layers);
        if (layeredOccupants == null) layeredOccupants = new(StringComparer.Ordinal);
        if (layeredOccupants.TryGetValue(key, out var cached))
        { RuleMetrics.Count("ai.layers.occupancyIndexReuse"); return cached.Cells; }
        var cells = BuildLayerOccupants(state, layers.ToHashSet(StringComparer.Ordinal));
        layeredOccupants.Add(key, (layers, cells));
        RuleMetrics.Count("ai.layers.occupancyIndexBuilds");
        RuleMetrics.Count("ai.layers.occupancyIndexUnitsScanned", state.Units.Count);
        return cells;
    }
    // The native selector walks the current army list directly. The immutable
    // R world has no linked list to borrow, so build its stable owner index once
    // per world snapshot and reuse it for every planning step in that snapshot.
    internal Dictionary<string, IReadOnlyList<UnitState>> OwnedUnits => ownedUnits ??= state.Units.GroupBy(unit => unit.Owner)
        .ToDictionary(group => group.Key, group => (IReadOnlyList<UnitState>)group.OrderBy(unit => unit.Cell)
            .ThenBy(unit => unit.Id, StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);
    internal Dictionary<string, IReadOnlyList<UnitState>> AiGroupUnits => aiGroupUnits ??= BuildAiGroupUnits(state);
    private static Dictionary<string, IReadOnlyList<UnitState>> BuildAiGroupUnits(WorldState world)
    {
        var groupByFaction = world.Factions.ToDictionary(faction => faction.Id, faction => faction.AiGroupId ?? faction.Id, StringComparer.Ordinal);
        return world.Units.GroupBy(unit => groupByFaction[unit.Owner])
            .ToDictionary(group => group.Key, group => (IReadOnlyList<UnitState>)group.OrderBy(unit => unit.Cell)
                .ThenBy(unit => unit.Id, StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);
    }
    private static bool SameAiGroupAssignments(WorldState first, WorldState second)
    {
        if (first.Factions.Count != second.Factions.Count) return false;
        var other = second.Factions.ToDictionary(faction => faction.Id, StringComparer.Ordinal);
        return first.Factions.All(faction => other.TryGetValue(faction.Id, out var next)
            && faction.AiGroupId == next.AiGroupId);
    }
    internal Dictionary<string, CommanderRuntime> Commanders => commanders ??= state.Commanders.ToDictionary(c => c.Id, StringComparer.Ordinal);
    internal IEnumerable<UnitState> AtCells(IReadOnlyCollection<int> cells)
    {
        unitOrder ??= state.Units.Select((unit, index) => (unit.Id, index))
            .ToDictionary(p => p.Id, p => p.index, StringComparer.Ordinal);
        return cells.Distinct().SelectMany(cell => Occupants.GetValueOrDefault(cell) ?? Array.Empty<UnitState>())
            .OrderBy(unit => unitOrder[unit.Id]);
    }
    internal IEnumerable<UnitState> Nearby(HexMap map, int center, int radius, bool includeCenter = false)
    {
        // Six-neighbor enumeration and restoring stable army order cost more
        // than one linear scan on sparse, small armies.
        if (6L * radius * (radius + 1L) >= state.Units.Count)
            return state.Units.Where(u => (includeCenter || u.Cell != center) && map.Distance(center, u.Cell) <= radius);
        unitOrder ??= state.Units.Select((unit, index) => (unit.Id, index)).ToDictionary(p => p.Id, p => p.index, StringComparer.Ordinal);
        // Candidate and dictionary insertion order must match the original army scan.
        return map.Within(center, radius, includeCenter).SelectMany(cell => Occupants.GetValueOrDefault(cell) ?? [])
            .OrderBy(u => unitOrder[u.Id]);
    }
    internal JurisdictionQueries Jurisdictions => jurisdictions ??= new(state);
    internal Dictionary<string, IReadOnlyList<int>> Targets
    {
        get
        {
            if (targets != null) return targets;
            if (state.Cells is FrozenWorldCells frozen)
            {
                // Most units stand on their own territory. Share its sorted
                // immutable target list directly; merge only off-territory units.
                var territory = frozen.OwnedCells;
                var extra = state.Units.Where(u => state.Cells[u.Cell].Owner != u.Owner)
                    .GroupBy(u => u.Owner).ToDictionary(g => g.Key, g => g.Select(u => u.Cell).Distinct().ToArray(), StringComparer.Ordinal);
                targets = state.Factions.ToDictionary(f => f.Id, f =>
                {
                    var owned = territory.GetValueOrDefault(f.Id) ?? Array.Empty<int>();
                    return extra.TryGetValue(f.Id, out var positions)
                        ? (IReadOnlyList<int>)Array.AsReadOnly(owned.Concat(positions).Distinct().OrderBy(i => i).ToArray()) : owned;
                }, StringComparer.Ordinal);
                RuleMetrics.Count("queries.targets.ownedTerritory");
                return targets;
            }
            var cells = state.Factions.ToDictionary(f => f.Id, _ => new HashSet<int>(), StringComparer.Ordinal);
            RuleMetrics.Count("queries.targets.scanned", state.Cells.Count);
            for (int i = 0; i < state.Cells.Count; i++)
                if (state.Cells[i].Owner is string owner) cells[owner].Add(i);
            foreach (var unit in state.Units) cells[unit.Owner].Add(unit.Cell);
            return targets = cells.ToDictionary(p => p.Key,
                p => (IReadOnlyList<int>)Array.AsReadOnly(p.Value.OrderBy(i => i).ToArray()), StringComparer.Ordinal);
        }
    }
    internal AiQueries Ai(WorldAiRules rules)
    {
        if (!ReferenceEquals(rulesEpoch, PlanningScope.QueryRulesEpoch))
        { ai.Clear(); rulesEpoch = PlanningScope.QueryRulesEpoch; }
        if (!ai.TryGetValue(rules, out var result)) ai.Add(rules, result = new());
        return result;
    }
    internal (MovementCell[] Cells, string Camp) Movement(string owner)
    {
        string key = state.DiplomaticRelations.Count == 0 ? "" : owner;
        if (!movement.TryGetValue(key, out var result))
        {
            var camps = state.Factions.ToDictionary(f => f.Id,
                f => state.DiplomaticRelations.Count == 0 ? f.Camp : WorldDiplomacy.Allied(state, owner, f.Id) ? "allied" : "other", StringComparer.Ordinal);
            var cells = state.Cells.Select((c, i) => {
                string? camp = Occupants.TryGetValue(i, out var units) ? camps[units[0].Owner] : null;
                return c.Terrain.OccupantCamp == camp ? c.Terrain : c.Terrain with { OccupantCamp = camp };
            }).ToArray();
            movement.Add(key, result = (cells, camps[owner]));
        }
        return (result.Cells, state.DiplomaticRelations.Count == 0 ? Factions[owner].Camp : result.Camp);
    }
    internal (MovementCell[] Cells, string Camp) LayeredMovement(UnitState unit)
    {
        int mask = 0;
        foreach (string layer in WorldUnitLayers.Occupies(state, unit.Combatant.Profile)) mask |= layer == "air" ? 2 : 1;
        int airCost = WorldUnitLayers.Air(state, unit)
            ? state.UnitLayers!.Profiles[unit.Combatant.Profile.Id].MovementCost : 0;
        // Owners with exactly the same pass-through relations see the same
        // occupancy map. Do not infer this from camp alone: explicit diplomacy
        // can override it. The signature belongs only to this exact world.
        if (!movementPartners.TryGetValue(unit.Owner, out string? partner))
        {
            string signature = string.Concat(state.Factions.Select(f =>
                WorldDiplomacy.Allied(state, unit.Owner, f.Id) ? '1' : '0'));
            if (!movementSignatures.TryGetValue(signature, out partner))
                movementSignatures.Add(signature, partner = unit.Owner);
            movementPartners.Add(unit.Owner, partner);
        }
        var key = (partner, mask, airCost);
        if (layeredMovement.TryGetValue(key, out var result))
        {
            RuleMetrics.Count("navigation.layeredMapReuse");
            return result;
        }
        if (inheritedMovement.TryGetValue(key, out var seed))
        {
            inheritedMovement.Remove(key);
            var cells = seed.Cells;
            if (seed.Edits != null)
            {
                cells = (MovementCell[])cells.Clone();
                var touched = new HashSet<int>();
                for (var edit = seed.Edits; edit != null; edit = edit.Previous) touched.UnionWith(edit.Cells);
                var occupants = LayeredOccupants(unit.Combatant.Profile);
                string Camp(string owner) => state.DiplomaticRelations.Count == 0 ? Factions[owner].Camp
                    : WorldDiplomacy.Allied(state, unit.Owner, owner) ? "allied" : "other";
                foreach (int cell in touched)
                {
                    string? camp = null;
                    if (occupants.TryGetValue(cell, out var local))
                        foreach (var value in local)
                        {
                            camp = Camp(value.Owner);
                            if (camp != seed.Camp) break;
                        }
                    if (cells[cell].OccupantCamp != camp) cells[cell] = cells[cell] with { OccupantCamp = camp };
                }
                RoundNavigationScheduler.RecordOccupancyPatch(seed.Cells, cells, touched);
                RuleMetrics.Count("navigation.layeredPatchedCells", touched.Count);
            }
            result = (cells, seed.Camp);
            layeredMovement.Add(key, result);
            RuleMetrics.Count("navigation.layeredInheritedMaps");
            RuleMetrics.Count("navigation.layeredTerrainVisitsAvoided", cells.Length);
            return result;
        }
        // Base maps belong to this exact world's existing query scope. Origin,
        // budget, transport, geography and command grants are applied afterwards.
        result = WorldActions.PrepareMovementMap(state, unit);
        layeredMovement.Add(key, result);
        return result;
    }
    internal sealed class AiQueries
    {
        private readonly WeakReference<AiQueries>? previous;
        private readonly HashSet<int>? invalidCells;
        private bool sealedReads;
        internal AiQueries() { }
        internal AiQueries(AiQueries source, HashSet<int>? invalid)
        { previous = new(source); invalidCells = invalid; }
        private AiQueries(WeakReference<AiQueries>? parent, HashSet<int>? invalid)
        { previous = parent; invalidCells = invalid; }
        internal void Seal() => sealedReads = true;
        internal AiQueries WorkerCache() => new(previous, invalidCells);
        private AiQueries? Previous => previous != null && previous.TryGetTarget(out var parent) ? parent : null;
        internal readonly Dictionary<UnitState, AiUnitFacts> Units = new(ReferenceComparer<UnitState>.Instance);
        internal readonly Dictionary<int, AiSiteFacts> Sites = new();
        internal readonly Dictionary<int, AiStrategyGoal> Goals = new();
        internal readonly Dictionary<(string Profile, bool AtSea, int Cell), AiStrategyGoal> LayerGoals = new();
        internal bool TryUnit(UnitState key, out AiUnitFacts value)
        {
            var cursor = this;
            for (int depth = 0; cursor != null && depth < 8; depth++, cursor = cursor.Previous)
                if (cursor.Units.TryGetValue(key, out value!))
                { if (depth > 0) RuleMetrics.Count("ai.facts.inheritedUnitHits"); return true; }
            value = null!; return false;
        }
        internal bool TrySite(int key, out AiSiteFacts value)
        {
            var cursor = this;
            for (int depth = 0; cursor != null && depth < 8; depth++, cursor = cursor.Previous)
            {
                if (cursor.Sites.TryGetValue(key, out value!))
                { if (depth > 0) RuleMetrics.Count("ai.facts.inheritedSiteHits"); return true; }
                if (cursor.invalidCells?.Contains(key) == true) break;
            }
            value = null!; return false;
        }
        internal bool TryGoal(int cell, (string Profile, bool AtSea, int Cell)? layer, out AiStrategyGoal value)
        {
            var cursor = this;
            for (int depth = 0; cursor != null && depth < 8; depth++, cursor = cursor.Previous)
            {
                bool found = layer.HasValue ? cursor.LayerGoals.TryGetValue(layer.Value, out value!) : cursor.Goals.TryGetValue(cell, out value!);
                if (found) { if (depth > 0) RuleMetrics.Count("ai.facts.inheritedGoalHits"); return true; }
                if (cursor.invalidCells?.Contains(cell) == true) break;
            }
            value = null!; return false;
        }
        internal void Remember(UnitState key, AiUnitFacts value) { if (!sealedReads) Units[key] = value; }
        internal void Remember(int key, AiSiteFacts value) { if (!sealedReads) Sites[key] = value; }
        internal void RememberGoal(int cell, (string Profile, bool AtSea, int Cell)? layer, AiStrategyGoal value)
        { if (!sealedReads) { if (layer.HasValue) LayerGoals[layer.Value] = value; else Goals[cell] = value; } }
    }
    private sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
    {
        internal static readonly ReferenceComparer<T> Instance = new();
        public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
        public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
    }
}

internal sealed class JurisdictionQueries(WorldState state)
{
    private readonly Dictionary<int, int[]> cells = state.Jurisdictions!.CellCenters
        .Select((center, cell) => (center, cell)).Where(p => p.center >= 0)
        .GroupBy(p => p.center).ToDictionary(g => g.Key, g => g.Select(p => p.cell).ToArray());
    internal readonly HashSet<int> Detached = new(state.Jurisdictions!.DetachedCells);
    private readonly Dictionary<string, int[]> allowed = new(StringComparer.Ordinal);

    internal IReadOnlyList<int> Cells(int center) => cells.TryGetValue(center, out var result) ? result : Array.Empty<int>();
    internal IReadOnlyList<int> Allowed(string owner)
    {
        if (allowed.TryGetValue(owner, out var result)) return result;
        var centers = new HashSet<int>(cells.Keys.Where(c => state.Cells[c].Owner == owner));
        foreach (var edge in state.Jurisdictions!.Borders)
        {
            if (state.Cells[edge.First].Owner == owner) centers.Add(edge.Second);
            if (state.Cells[edge.Second].Owner == owner) centers.Add(edge.First);
        }
        allowed.Add(owner, result = centers.ToArray());
        return result;
    }
}
