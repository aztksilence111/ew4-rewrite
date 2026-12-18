using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Ew4.Core;

// Each node has one producer and one consumption point. Jobs may start and
// finish at different times; earlier conflicting jobs retain precedence.
// Workers receive immutable numeric task inputs, never a live rule world.
internal sealed class GroupTaskScheduler : IDisposable
{
    internal sealed class Access
    {
        internal HashSet<string> Reads { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> Writes { get; } = new(StringComparer.Ordinal);
        internal HashSet<int> ReadCells { get; } = new();
        internal Access Snapshot()
        {
            var copy = new Access(); copy.Reads.UnionWith(Reads); copy.Writes.UnionWith(Writes);
            copy.ReadCells.UnionWith(ReadCells); return copy;
        }
        internal bool Conflicts(Access other) => Writes.Overlaps(other.Reads) || Writes.Overlaps(other.Writes)
            || Reads.Overlaps(other.Writes) || CellWriteOverlap(Writes, other.ReadCells) || CellWriteOverlap(other.Writes, ReadCells);
        private static bool CellWriteOverlap(HashSet<string> writes, HashSet<int> cells)
        {
            if (cells.Count == 0) return false;
            foreach (string value in writes)
            {
                if (!value.StartsWith("cell:", StringComparison.Ordinal)) continue;
                string number = value.Substring(5);
                if (int.TryParse(number, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int cell)
                    && cells.Contains(cell) && number == cell.ToString(System.Globalization.CultureInfo.InvariantCulture)) return true;
            }
            return false;
        }
    }
    internal abstract class Job
    {
        internal Access Access { get; }
        internal CancellationTokenSource Cancellation { get; } = new();
        internal bool Running, Completed, Consumed;
        protected Job(Access access) { Access = access; }
        internal abstract void Execute();
        internal abstract void CancelQueued();
    }
    internal sealed class Job<T> : Job
    {
        private readonly Func<CancellationToken, T> solve;
        private readonly TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task<T> Result => completion.Task;
        internal Job(Access access, Func<CancellationToken, T> solve) : base(access) { this.solve = solve; }
        internal override void Execute()
        {
            try { Cancellation.Token.ThrowIfCancellationRequested(); completion.TrySetResult(solve(Cancellation.Token)); }
            catch (OperationCanceledException) { completion.TrySetCanceled(); }
            catch (Exception error) { completion.TrySetException(error); }
        }
        internal override void CancelQueued() { Cancellation.Cancel(); completion.TrySetCanceled(); }
    }
    private readonly object gate = new();
    private readonly List<Job> jobs = new();
    private readonly Task[] workers;
    private bool closing;
    internal GroupTaskScheduler(int workers)
    {
        this.workers = Enumerable.Range(0, Math.Clamp(workers, 1, 4)).Select(_ => Task.Run(Run)).ToArray();
    }
    internal Job<T> Submit<T>(Access access, Func<CancellationToken, T> solve)
    {
        lock (gate)
        {
            if (closing) throw new ObjectDisposedException(nameof(GroupTaskScheduler));
            var job = new Job<T>(access.Snapshot(), solve); jobs.Add(job); Monitor.PulseAll(gate); return job;
        }
    }
    private bool Runnable(int index)
    {
        var candidate = jobs[index];
        if (candidate.Running || candidate.Completed || candidate.Cancellation.IsCancellationRequested) return false;
        for (int i = 0; i < jobs.Count; i++)
        {
            var other = jobs[i];
            if (other.Consumed && !other.Running || ReferenceEquals(other, candidate)) continue;
            if ((i < index || other.Running) && candidate.Access.Conflicts(other.Access)) return false;
        }
        return true;
    }
    private void Run()
    {
        while (true)
        {
            Job job;
            lock (gate)
            {
                int index;
                while (true)
                {
                    if (closing) return;
                    index = jobs.FindIndex(value => !value.Running && !value.Completed);
                    if (index >= 0)
                    {
                        index = -1;
                        for (int i = 0; i < jobs.Count; i++) if (Runnable(i)) { index = i; break; }
                        if (index >= 0) break;
                    }
                    Monitor.Wait(gate);
                }
                job = jobs[index]; job.Running = true;
            }
            job.Execute();
            lock (gate)
            {
                job.Running = false; job.Completed = true;
                if (job.Consumed) { jobs.Remove(job); job.Cancellation.Dispose(); }
                Monitor.PulseAll(gate);
            }
        }
    }
    internal T Take<T>(Job<T> job, CancellationToken cancellation)
    {
        bool terminal = false;
        try
        {
            try { job.Result.Wait(cancellation); }
            catch (AggregateException) { terminal = true; job.Result.GetAwaiter().GetResult(); throw; }
            terminal = true;
            return job.Result.GetAwaiter().GetResult();
        }
        finally
        {
            // Faulted/cancelled producers also release their dependencies.
            // Cancelling only the waiter leaves the original producer intact.
            if (terminal)
                lock (gate)
                {
                    if (job.Consumed) throw new InvalidOperationException("Group task was consumed twice");
                    job.Consumed = true;
                    if (!job.Running) { jobs.Remove(job); job.Cancellation.Dispose(); }
                    Monitor.PulseAll(gate);
                }
        }
    }
    internal void Cancel(Job job)
    {
        lock (gate)
        {
            if (job.Consumed) return;
            job.Cancellation.Cancel(); job.Consumed = true;
            if (!job.Running) { job.CancelQueued(); jobs.Remove(job); job.Cancellation.Dispose(); }
            Monitor.PulseAll(gate);
        }
    }
    public void Dispose()
    {
        lock (gate)
        {
            closing = true;
            foreach (var job in jobs) { job.Cancellation.Cancel(); if (!job.Running) job.CancelQueued(); }
            Monitor.PulseAll(gate);
        }
        Task.WaitAll(workers);
        foreach (var job in jobs) job.Cancellation.Dispose();
        jobs.Clear();
    }
}
