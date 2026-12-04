using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Ew4.Core;

// Queries belong to one world or its RNG-only projection. The host may retain
// them only for a task's detached world; rule-derived facts remain slice-local.
internal sealed class PlanningQueries(WorldState state)
{
    internal bool Supported { get; } = PlanningScope.CanQueryWorld(state);
    private bool ready;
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
    private Dictionary<string, CommanderRuntime>? commanders;
    private Dictionary<string, int>? unitOrder;
    private Dictionary<string, IReadOnlyList<int>>? targets;
    private JurisdictionQueries? jurisdictions;
    private readonly Dictionary<string, (MovementCell[] Cells, string Camp)> movement = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Owner, int Layers, int AirCost), (MovementCell[] Cells, string Camp)> layeredMovement = new();
    private readonly Dictionary<WorldAiRules, AiQueries> ai = new(ReferenceComparer<WorldAiRules>.Instance);
    private object? rulesEpoch;
    internal Dictionary<string, FactionState> Factions => factions ??= state.Factions.ToDictionary(f => f.Id, StringComparer.Ordinal);
    internal Dictionary<int, UnitState[]> Occupants => occupants ??= state.Units.GroupBy(u => u.Cell).ToDictionary(g => g.Key, g => g.ToArray());
    internal Dictionary<int, UnitState[]> OrderedOccupants => orderedOccupants ??= Occupants.ToDictionary(p => p.Key,
        p => p.Value.Length < 2 ? p.Value : p.Value.OrderBy(u => u.Id, StringComparer.Ordinal).ToArray());
    internal Dictionary<string, UnitState> Units => units ??= state.Units.ToDictionary(u => u.Id, StringComparer.Ordinal);
    internal Dictionary<string, CommanderRuntime> Commanders => commanders ??= state.Commanders.ToDictionary(c => c.Id, StringComparer.Ordinal);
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
        var key = (unit.Owner, mask, airCost);
        if (layeredMovement.TryGetValue(key, out var result))
        {
            RuleMetrics.Count("navigation.layeredMapReuse");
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
        internal readonly Dictionary<UnitState, AiUnitFacts> Units = new(ReferenceComparer<UnitState>.Instance);
        internal readonly Dictionary<int, AiSiteFacts> Sites = new();
        internal readonly Dictionary<int, AiStrategyGoal> Goals = new();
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
