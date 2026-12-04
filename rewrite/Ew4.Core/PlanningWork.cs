using System;
using System.Runtime.CompilerServices;

namespace Ew4.Core;

// A task uses detached input or a lease of the serialized host's private input.
// Only the host may request a lease after checking every transaction adapter.
// Public rule entry points keep their original caller-owned input contract.
internal enum PlanningInputOwnership { Caller, Detached, HostSession }

internal sealed class PlanningTaskContext : IDisposable
{
    internal ConditionalWeakTable<WorldState, PlanningQueries> Queries { get; } = new();
    internal WorldState World { get; private set; }
    internal PlanningTaskContext(WorldState source, bool detached = true)
    {
        if (detached)
        {
            using var snapshots = PlanningScope.BeginSnapshots(true);
            World = source.Copy();
        }
        else World = source;
        RuleMetrics.Count("planning.task.prepared");
    }
    public void Dispose() { Queries.Clear(); World = null!; }
}

// Both players and enemies advance planning work and publish only a completed
// plan. The using scope is entered on the executing thread, never across yields.
internal abstract class PlanningWork<T> : IDisposable where T : class
{
    private PlanningTaskContext? context;
    private WorldState? source;
    private bool disposed;
    protected WorldState State { get; private set; }
    protected PlanningWork(WorldState source, PlanningInputOwnership ownership)
    {
        this.source = source;
        // HostSession is a lease of ClientGame's private input while its
        // serialized dispatcher permits only planning and detached read queries.
        // It cannot be inferred from an IReadOnlyList, revision or public world.
        context = ownership == PlanningInputOwnership.Caller ? null
            : new(source, detached: ownership != PlanningInputOwnership.HostSession);
        State = context?.World ?? source;
    }
    protected bool MatchesSource(WorldState world) => !disposed && ReferenceEquals(source, world);
    internal T? Result { get; private protected set; }
    internal bool Advance()
    {
        if (disposed) throw new ObjectDisposedException(GetType().Name);
        if (Result != null) return true;
        using var execution = context == null ? null : PlanningScope.BeginTask(context);
        RuleMetrics.Count("planning.task.slices");
        try { return AdvanceCore(); }
        catch { Dispose(); throw; }
    }
    protected abstract bool AdvanceCore();
    protected virtual void Release() { }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { Release(); }
        finally { context?.Dispose(); context = null; source = null; State = null!; }
    }
}
