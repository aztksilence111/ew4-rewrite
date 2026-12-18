using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Ew4.Core;

[Flags]
internal enum UnitWrite { None = 0, Position = 1, Action = 2, Combat = 4, Orders = 8 }

// Write-side evidence. Missing/unknown provenance invalidates consumers; it
// never starts a whole-world comparison to discover what might have changed.
internal sealed class WorldWriteJournal
{
    private int suppressed;
    internal readonly struct Lease : IDisposable
    {
        private readonly WorldWriteJournal? owner;
        internal Lease(WorldWriteJournal? owner) { this.owner = owner; if (owner != null) owner.suppressed++; }
        public void Dispose() { if (owner != null) owner.suppressed--; }
    }
    internal static Lease SuppressProjection() => new(RoundPlanningContext.Current?.Writes);
    internal sealed record UnitDelta(UnitState Before, UnitState After, UnitWrite Fields);
    private sealed record Part(Part? Previous, UnitDelta? Unit, IReadOnlyList<int>? Cells, string? StateKey,
        UnitState? Added = null, string? Faction = null);
    private sealed record Node(WeakReference<WorldState> Origin, Part? Tail)
    {
#if TRACE_WRITE_ORIGINS
        internal string? Diagnostic { get; init; }
#endif
    }
#if TRACE_WRITE_ORIGINS
    internal static Action<string>? TraceUnknownOrigin;
#endif
    internal sealed record Changes(bool Known, IReadOnlyDictionary<string, UnitDelta> Units, IReadOnlyList<int> Cells,
        IReadOnlyList<string> StateKeys)
    {
        internal IReadOnlyList<UnitState> Added { get; init; } = Array.Empty<UnitState>();
        internal IReadOnlyList<string> Factions { get; init; } = Array.Empty<string>();
        internal static Changes Unknown { get; } = new(false, new Dictionary<string, UnitDelta>(), Array.Empty<int>(), Array.Empty<string>());
    }
    private readonly ConditionalWeakTable<WorldState, Node> nodes = new();
    internal void Root(WorldState world)
    { nodes.Remove(world); nodes.Add(world, new(new(world), null)); }
    private Node Source(WorldState world) => nodes.GetValue(world, value => new(new(value), null)
    {
#if TRACE_WRITE_ORIGINS
        Diagnostic = string.Join(" > ", new System.Diagnostics.StackTrace().GetFrames()
            .Select(frame => frame.GetMethod()).Where(method => method?.DeclaringType?.Namespace == "Ew4.Core")
            .Skip(2).Take(6).Select(method => method!.DeclaringType!.Name + "." + method.Name))
#endif
    });
    private void Put(WorldState world, Node node)
    { nodes.Remove(world); nodes.Add(world, node); }
    private Node Continue(WorldState before, WorldState after)
    {
        var node = Source(before);
        return nodes.TryGetValue(after, out var partial) && ReferenceEquals(node.Origin, partial.Origin) ? partial : node;
    }
    internal void Alias(WorldState before, WorldState after)
    { if (suppressed == 0 && !ReferenceEquals(before, after)) Put(after, Source(before)); }
    internal void Unit(WorldState before, WorldState after, UnitState old, UnitState next, UnitWrite fields)
    {
        if (suppressed != 0) return;
        var node = Continue(before, after);
        Put(after, node with { Tail = new(node.Tail, new(old, next, fields), null, null) });
    }
    internal void State(WorldState before, WorldState after, string key)
    {
        if (suppressed != 0) return;
        var node = Continue(before, after); Put(after, node with { Tail = new(node.Tail, null, null, key) });
    }
    internal void Sites(WorldState before, WorldState after, int cell)
    {
        if (suppressed != 0) return;
        var node = Continue(before, after);
        Put(after, node with { Tail = new(node.Tail, null, new[] { cell }, null) });
    }
    internal void AddUnit(WorldState before, WorldState after, UnitState unit)
    {
        if (suppressed != 0) return;
        var node = Continue(before, after);
        Put(after, node with { Tail = new(node.Tail, null, null, null, Added: unit) });
    }
    internal void Faction(WorldState before, WorldState after, string id)
    {
        if (suppressed != 0) return;
        var node = Continue(before, after);
        Put(after, node with { Tail = new(node.Tail, null, null, null, Faction: id) });
    }
    internal void Movement(WorldState before, WorldState after, UnitState old, UnitState next, MovementOwnership? ownership)
    {
        if (suppressed != 0) return;
        if (!ReferenceEquals(before.Cells, after.Cells) && (ownership == null
            || !ReferenceEquals(ownership.Source, before) || !ReferenceEquals(ownership.Cells, after.Cells))) return;
        var node = Source(before);
        Put(after, node with { Tail = new(node.Tail, new(old, next, UnitWrite.Position | UnitWrite.Action | UnitWrite.Combat),
            ownership?.Changed, null) });
    }
    internal Changes Take(WorldState before, WorldState after)
    {
        if (!nodes.TryGetValue(after, out var node) || !node.Origin.TryGetTarget(out var origin) || !ReferenceEquals(origin, before))
        {
#if TRACE_WRITE_ORIGINS
            TraceUnknownOrigin?.Invoke(node?.Diagnostic ?? "untracked-final-state");
#endif
            RuleMetrics.Count("ai.writes.unknownTransactions"); return Changes.Unknown;
        }
        var units = new Dictionary<string, UnitDelta>(StringComparer.Ordinal);
        HashSet<int>? cells = null; HashSet<string>? keys = null;
        Dictionary<string, UnitState>? added = null; HashSet<string>? factions = null;
        for (var part = node.Tail; part != null; part = part.Previous)
        {
            if (part.Unit is { } delta)
                units[delta.After.Id] = units.TryGetValue(delta.After.Id, out var later)
                    ? new(delta.Before, later.After, later.Fields | delta.Fields) : delta;
            if (part.Cells is { Count: > 0 }) (cells ??= new()).UnionWith(part.Cells);
            if (part.StateKey is { } key) (keys ??= new(StringComparer.Ordinal)).Add(key);
            if (part.Added is { } addition)
            {
                (added ??= new(StringComparer.Ordinal))[addition.Id] = units.TryGetValue(addition.Id, out var changed)
                    ? changed.After : addition;
                units.Remove(addition.Id);
            }
            if (part.Faction is { } faction) (factions ??= new(StringComparer.Ordinal)).Add(faction);
        }
        RuleMetrics.Count("ai.writes.knownTransactions");
        return new(true, units, cells?.ToArray() ?? Array.Empty<int>(), keys?.ToArray() ?? Array.Empty<string>()) {
            Added = added?.Values.ToArray() ?? Array.Empty<UnitState>(), Factions = factions?.ToArray() ?? Array.Empty<string>() };
    }
}

// Read keys are explicit domains. Negative queries subscribe to their region
// even when the result is empty. A producer publishes each key once per commit.
internal readonly record struct PlanningReadKey(string Kind, string Id);
internal sealed class PlanningVersions
{
    internal Action<PlanningReadKey>? Changed { get; set; }
    internal Action? Invalidated { get; set; }
    private readonly Dictionary<PlanningReadKey, long> values = new();
    internal long Unknown { get; private set; }
    internal long Version(PlanningReadKey key) => values.GetValueOrDefault(key);
    private void Change(PlanningReadKey key) { values[key] = Version(key) + 1; Changed?.Invoke(key); }
    internal void Apply(WorldWriteJournal.Changes changes, WorldState before, WorldState after)
    {
        if (!changes.Known) { Unknown++; Invalidated?.Invoke(); return; }
        var touched = new HashSet<PlanningReadKey>();
        int width = after.Width;
        if (before.AiRandomState != after.AiRandomState) touched.Add(new("header", "aiRandom"));
        if (before.RandomState != after.RandomState) touched.Add(new("header", "random"));
        if (before.Round != after.Round || before.ActiveFaction != after.ActiveFaction || before.Phase != after.Phase)
            touched.Add(new("header", "turn"));
        void Occupancy(UnitState unit) => touched.Add(new("occupancy", (unit.Cell % width / 8 + ":" + unit.Cell / width / 8)));
        foreach (var pair in changes.Units)
        {
            var unit = pair.Value;
            touched.Add(new("unit", pair.Key));
            touched.Add(new("region-unit", unit.Before.Cell % width / 8 + ":" + unit.Before.Cell / width / 8));
            touched.Add(new("region-unit", unit.After.Cell % width / 8 + ":" + unit.After.Cell / width / 8));
            if ((unit.Fields & UnitWrite.Position) != 0)
            {
                Occupancy(unit.Before); Occupancy(unit.After);
                touched.Add(new("army", unit.Before.Owner)); touched.Add(new("army", unit.After.Owner));
            }
            if (!ReferenceEquals(unit.Before.Combatant.Profile, unit.After.Combatant.Profile))
            { touched.Add(new("army-profile", unit.Before.Owner)); touched.Add(new("army-profile", unit.After.Owner)); }
        }
        foreach (int cell in changes.Cells)
        {
            touched.Add(new("ownership", cell % width / 8 + ":" + cell / width / 8));
            if (before.Cells[cell].Owner is { } oldOwner) touched.Add(new("assets", oldOwner));
            if (after.Cells[cell].Owner is { } owner) touched.Add(new("assets", owner));
        }
        foreach (var unit in changes.Added)
        {
            touched.Add(new("unit", unit.Id)); touched.Add(new("army", unit.Owner));
            touched.Add(new("army-profile", unit.Owner)); Occupancy(unit);
            touched.Add(new("region-unit", unit.Cell % width / 8 + ":" + unit.Cell / width / 8));
        }
        foreach (var faction in changes.Factions)
        { touched.Add(new("economy", faction)); touched.Add(new("assets", faction)); }
        foreach (string key in changes.StateKeys)
        {
            touched.Add(new("state", key));
            int slash = key.LastIndexOf('/');
            if (slash > 0) touched.Add(new("state-group", key.Substring(0, slash)));
        }
        foreach (var key in touched) Change(key);
        RuleMetrics.Count("ai.writes.versionsChanged", touched.Count);
    }
    internal sealed record Certificate(long Unknown, (PlanningReadKey Key, long Version)[] Reads);
    internal Certificate Capture(IEnumerable<PlanningReadKey> reads) => new(Unknown, reads.Distinct().Select(key => (key, Version(key))).ToArray());
    internal bool Matches(Certificate certificate) => certificate.Unknown == Unknown
        && certificate.Reads.All(read => Version(read.Key) == read.Version);
}
