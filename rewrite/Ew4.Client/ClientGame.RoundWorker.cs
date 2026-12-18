using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Ew4.Core;

namespace Ew4.Client;

public sealed partial class ClientGame
{
    // One producer owns the entire rules job. The caller only starts, polls,
    // joins or consumes it. No polling request advances the rules simulation.
    private sealed class RoundWorker(Action<CancellationToken> run) : IDisposable
    {
        private readonly CancellationTokenSource cancellation = new();
        private readonly bool diagnostics = RuleMetrics.Enabled;
        private Task? task;
        private sealed record Metrics(IReadOnlyDictionary<string, double> Phases, IReadOnlyDictionary<string, long> Counts);
        private Metrics? published, delivered;
        private RuleMetrics? collector;
        private long lastCheckpoint, lastAllocation;
        internal void Checkpoint(bool force = false)
        {
            if (collector == null) return;
            long now = Stopwatch.GetTimestamp();
            if (!force && Stopwatch.GetElapsedTime(lastCheckpoint, now).TotalMilliseconds < 200) return;
            long allocation = GC.GetAllocatedBytesForCurrentThread();
            RuleMetrics.Count("ai.roundJob.workerAllocatedBytes", allocation - lastAllocation);
            lastAllocation = allocation; lastCheckpoint = now;
            Volatile.Write(ref published, new(collector.Snapshot(), collector.Counts()));
        }
        internal bool Running => task is { IsCompleted: false };
        internal bool Poll()
        {
            task ??= Task.Run(Execute);
            Drain();
            if (!task.IsCompleted) return false;
            task.GetAwaiter().GetResult(); Drain(); return true;
        }
        private void Execute()
        {
            using var metrics = diagnostics ? RuleMetrics.Begin() : null;
            collector = metrics;
            lastAllocation = GC.GetAllocatedBytesForCurrentThread(); lastCheckpoint = Stopwatch.GetTimestamp();
            try { run(cancellation.Token); }
            finally
            {
                Checkpoint(force: true); collector = null;
            }
        }
        private void Drain()
        {
            var snapshot = Volatile.Read(ref published);
            if (snapshot == null || ReferenceEquals(snapshot, delivered)) return;
            var before = delivered;
            var phases = snapshot.Phases.ToDictionary(pair => pair.Key,
                pair => pair.Key.EndsWith(".max", StringComparison.Ordinal) ? pair.Value
                    : pair.Value - (before?.Phases.GetValueOrDefault(pair.Key) ?? 0), StringComparer.Ordinal);
            var counts = snapshot.Counts.ToDictionary(pair => pair.Key,
                pair => pair.Value - (before?.Counts.GetValueOrDefault(pair.Key) ?? 0), StringComparer.Ordinal);
            RuleMetrics.Merge(phases, counts); delivered = snapshot;
        }
        public void Dispose()
        {
            cancellation.Cancel();
            try { task?.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { }
            catch when (task?.IsFaulted == true) { }
            Drain(); cancellation.Dispose();
        }
    }
}
