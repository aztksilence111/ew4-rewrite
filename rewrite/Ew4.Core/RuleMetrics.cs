using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Ew4.Core;

// Opt-in, synchronous request diagnostics. Disabled calls allocate nothing and do not inspect the world.
public sealed class RuleMetrics : IDisposable
{
    [ThreadStatic] private static RuleMetrics? current;
    private readonly RuleMetrics? previous;
    private readonly Dictionary<string, double> durations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> counts = new(StringComparer.Ordinal);
    private bool disposed;
    private string? attribution;

    private RuleMetrics() { previous = current; current = this; }
    public static RuleMetrics Begin() => new();
    public static bool Enabled => current != null;
    // Called by the request thread with a worker-produced immutable delta.
    // Each counter/phase is transferred once; maxima are never added.
    public static void Merge(IReadOnlyDictionary<string, double> phases, IReadOnlyDictionary<string, long> values)
    {
        if (current is not { } owner) return;
        foreach (var pair in phases)
            owner.durations[pair.Key] = pair.Key.EndsWith(".max", StringComparison.Ordinal)
                ? Math.Max(owner.durations.GetValueOrDefault(pair.Key), pair.Value)
                : owner.durations.GetValueOrDefault(pair.Key) + pair.Value;
        foreach (var pair in values) owner.counts[pair.Key] = owner.counts.GetValueOrDefault(pair.Key) + pair.Value;
    }
    public static IDisposable? Measure(string name) => current == null ? null : new Phase(current, name);
    public static IDisposable? Attribute(string name) => current == null ? null : new Attribution(current, name);
    public static IDisposable? MeasureAttributed(string name) => current == null ? null
        : new Phase(current, name + ".from." + (current.attribution ?? "other"));
    public static void Count(string name, long amount = 1)
    {
        if (current is { } owner) owner.counts[name] = owner.counts.GetValueOrDefault(name) + amount;
    }
    public IReadOnlyDictionary<string, double> Snapshot() => durations.ToDictionary(p => p.Key, p => Math.Round(p.Value, 3), StringComparer.Ordinal);
    public IReadOnlyDictionary<string, long> Counts() => new Dictionary<string, long>(counts, StringComparer.Ordinal);
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; current = previous;
    }
    private sealed class Attribution : IDisposable
    {
        private readonly RuleMetrics owner;
        private readonly string? previous;
        private bool finished;
        internal Attribution(RuleMetrics owner, string name)
        {
            this.owner = owner; previous = owner.attribution;
            owner.attribution = previous == null ? name : previous + "." + name;
        }
        public void Dispose()
        {
            if (finished) return;
            finished = true; owner.attribution = previous;
        }
    }
    private sealed class Phase(RuleMetrics owner, string name) : IDisposable
    {
        private readonly long started = Stopwatch.GetTimestamp();
        private bool finished;
        public void Dispose()
        {
            if (finished) return;
            finished = true;
            double elapsed = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
            owner.durations[name] = owner.durations.GetValueOrDefault(name) + elapsed;
            owner.durations[name + ".max"] = Math.Max(owner.durations.GetValueOrDefault(name + ".max"), elapsed);
            owner.counts[name + ".calls"] = owner.counts.GetValueOrDefault(name + ".calls") + 1;
        }
    }
}
