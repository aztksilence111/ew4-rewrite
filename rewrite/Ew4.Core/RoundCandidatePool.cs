using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Ew4.Core;

// One bounded worker budget for demanded and speculative read-only jobs.
// Demanded work takes priority; no per-unit Task/Semaphore worker hierarchy.
internal sealed class RoundCandidatePool : IDisposable
{
    private readonly object gate = new();
    private readonly Queue<Action> demanded = new(), ahead = new();
    private readonly Task[] workers;
    private bool closing;
    internal RoundCandidatePool(int count)
    {
        workers = new Task[count];
        for (int i = 0; i < count; i++) workers[i] = Task.Run(Work);
    }
    internal Task<T> Submit<T>(Func<T> action, bool speculative = false)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate)
        {
            if (closing) throw new ObjectDisposedException(nameof(RoundCandidatePool));
            (speculative ? ahead : demanded).Enqueue(() => {
                try { completion.TrySetResult(action()); }
                catch (OperationCanceledException) { completion.TrySetCanceled(); }
                catch (Exception error) { completion.TrySetException(error); }
            });
            Monitor.Pulse(gate);
        }
        return completion.Task;
    }
    private void Work()
    {
        while (true)
        {
            Action action;
            lock (gate)
            {
                while (!closing && demanded.Count == 0 && ahead.Count == 0) Monitor.Wait(gate);
                if (demanded.Count != 0) action = demanded.Dequeue();
                else if (ahead.Count != 0) action = ahead.Dequeue();
                else return;
            }
            action();
        }
    }
    public void Dispose()
    { lock (gate) { closing = true; Monitor.PulseAll(gate); } Task.WaitAll(workers); }
}
