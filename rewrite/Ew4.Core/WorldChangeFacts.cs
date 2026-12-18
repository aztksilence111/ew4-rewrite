using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

// Facts about an observed transition of the serialized host's private worlds.
// This is a consumer journal, never permission to bypass rule validation.
// Unknown callbacks invalidate the request cache through PlanningScope.
internal sealed class WorldChangeFacts(WorldState before, WorldState after)
{
    internal WorldState Before { get; } = before;
    internal WorldState After { get; } = after;
    private Dictionary<string, UnitState>? oldUnits, newUnits;
    internal IReadOnlyDictionary<string, UnitState> OldUnits => oldUnits ??= Before.Units.ToDictionary(u => u.Id, StringComparer.Ordinal);
    internal IReadOnlyDictionary<string, UnitState> NewUnits => newUnits ??= After.Units.ToDictionary(u => u.Id, StringComparer.Ordinal);
    private string[]? added, removed, updated;
    private bool unitChangesReady;
    private IReadOnlyList<(UnitState Before, UnitState After)>? unitChanges;
    internal IReadOnlyList<(UnitState Before, UnitState After)>? SameMembershipChanges
    {
        get
        {
            if (unitChangesReady) return unitChanges;
            unitChangesReady = true;
            IReadOnlyList<(UnitState Before, UnitState After)> changed;
            if (Before.Units is FrozenWorldUnits old && After.Units is FrozenWorldUnits next && old.Count == next.Count)
                changed = next.ChangesFrom(old);
            else if (Before.Units is DetachedUnitSnapshot oldDetached && After.Units is DetachedUnitSnapshot nextDetached
                && oldDetached.Count == nextDetached.Count && nextDetached.TryChangesFrom(oldDetached, out var journal))
                changed = journal;
            else return null;
            if (changed.Any(p => p.Before.Id != p.After.Id)) return null;
            return unitChanges = changed;
        }
    }
    internal IReadOnlyList<string> AddedUnits => added ??= SameMembershipChanges != null ? []
        : After.Units.Where(u => !OldUnits.ContainsKey(u.Id)).Select(u => u.Id).ToArray();
    internal IReadOnlyList<string> RemovedUnits => removed ??= SameMembershipChanges != null ? []
        : Before.Units.Where(u => !NewUnits.ContainsKey(u.Id)).Select(u => u.Id).ToArray();
    // Record equality is conservative for nested containers: detached copies
    // may report additional updates, but cannot hide a change in owned input.
    internal IReadOnlyList<string> UpdatedUnits => updated ??= SameMembershipChanges is { } changes
        ? changes.Where(p => p.Before != p.After).Select(p => p.After.Id).ToArray()
        : After.Units.Where(u => !OldUnits.TryGetValue(u.Id, out var previous) || previous != u).Select(u => u.Id).ToArray();
    private IReadOnlyList<int>? cells;
    internal IReadOnlyList<int> Cells => cells ??= WorldExecutionContext.ChangedCells(
        WorldExecutionContext.CaptureCells(Before.Cells), After.Cells);
    private bool? events;
    internal bool Events => events ??= !Before.TriggeredEvents.SequenceEqual(After.TriggeredEvents)
        || !Before.TriggeredScenarioEvents.SequenceEqual(After.TriggeredScenarioEvents)
        || Before.ScenarioEventProgress.Count != After.ScenarioEventProgress.Count
        || Before.ScenarioEventProgress.Any(p => !After.ScenarioEventProgress.TryGetValue(p.Key, out var value) || value != p.Value);
    private string[]? stateKeys;
    internal IReadOnlyList<string> StateKeys => stateKeys ??= Before.ExtensionState.Keys.Concat(After.ExtensionState.Keys)
        .Distinct(StringComparer.Ordinal).Where(k => Before.ExtensionState.TryGetValue(k, out var first)
            != After.ExtensionState.TryGetValue(k, out var last) || first != last).ToArray();
    private string[]? factions;
    internal IReadOnlyList<string> Factions => factions ??= Before.Factions.Select(f => f.Id).Concat(After.Factions.Select(f => f.Id))
        .Distinct(StringComparer.Ordinal).Where(id => Before.Factions.SingleOrDefault(f => f.Id == id)
            != After.Factions.SingleOrDefault(f => f.Id == id)).ToArray();
}
