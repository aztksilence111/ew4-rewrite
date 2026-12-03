using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

// Engine-owned persistent pages. A movement candidate replaces one page, while
// unchanged units and pages remain shared. Public arrays never acquire ownership.
internal sealed class FrozenWorldUnits : IReadOnlyList<UnitState>
{
    private const int PageSize = 32;
    private readonly UnitState[][] pages;
    public int Count { get; }
    private FrozenWorldUnits(UnitState[][] pages, int count) { this.pages = pages; Count = count; }
    public UnitState this[int index] => index >= 0 && index < Count ? pages[index / PageSize][index % PageSize]
        : throw new ArgumentOutOfRangeException(nameof(index));
    private static bool Shareable(UnitState unit) => unit.PlayerControl?.Goals == null
        && unit.Orders.All(o => o.Participants == null && o.Positions == null);

    internal static IReadOnlyList<UnitState> Copy(IReadOnlyList<UnitState> source)
    {
        if (source is FrozenWorldUnits)
        { RuleMetrics.Count("world.units.pageReuse"); return source; }
        var units = source.Select(WorldState.CopyUnit).ToArray();
        RuleMetrics.Count("world.units.frozenRecords", units.Length);
        // These public payloads still contain mutable arrays. Keep copying them.
        if (units.Any(u => !Shareable(u))) return Array.AsReadOnly(units);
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
        if (source is not FrozenWorldUnits owned || !Shareable(replacement))
            return Array.AsReadOnly(source.Select(u => u.Id == id ? replacement : u).ToArray());
        var pages = (UnitState[][])owned.pages.Clone();
        for (int p = 0; p < pages.Length; p++)
        {
            UnitState[]? changed = null;
            for (int i = 0; i < pages[p].Length; i++)
                if (pages[p][i].Id == id)
                {
                    changed ??= (UnitState[])pages[p].Clone();
                    changed[i] = WorldState.CopyUnit(replacement);
                }
            if (changed != null) { pages[p] = changed; RuleMetrics.Count("world.units.copiedSlots", changed.Length); }
        }
        return new FrozenWorldUnits(pages, owned.Count);
    }
    public IEnumerator<UnitState> GetEnumerator()
    { foreach (var page in pages) foreach (var unit in page) yield return unit; }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
