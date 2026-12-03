using System.Runtime.CompilerServices;
using Ew4.Core;

internal static class ExecutionContextChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message) { checks++; if (!value) throw new InvalidOperationException(message); }
        var world = WorldChecks.Example();
        using var snapshots = PlanningScope.Begin(new WorldAiRules(), new(), new(), snapshots: true);
        var first = (FrozenWorldCells)FrozenWorldCells.Copy(world.Cells);
        _ = first.OwnedCells;
        var writer = new OwnershipBuffer(first);
        writer.SetOwner(1, "winner"); writer.SetOwner(0, null);
        writer.SetOwner(2, "winner"); writer.SetOwner(2, "loser");
        var second = (FrozenWorldCells)writer.Seal();
        bool revoked = false;
        try { writer.SetOwner(3, "winner"); } catch (InvalidOperationException) { revoked = true; }
        Check(revoked, "Sealed ownership writer remained writable");
        Check(second.TryChangesFrom(first, out var changed) && changed.SequenceEqual(new[] { 0, 1 }), "Owner journal included reverted writes or lost order");
        Check(first[0].Owner == "loser" && first[1].Owner == "loser", "Ownership writer mutated its source");
        Check(ReferenceEquals(PlanningScope.Queries(world with { Cells = first })!.Targets["winner"], first.OwnedCells["winner"]),
            "Targets recopied territory when every army stood on owned ground");
        using (var metrics = RuleMetrics.Begin())
        {
            _ = second.OwnedCells;
            Check(metrics.Counts().GetValueOrDefault("queries.territory.inherited") == 1
                && metrics.Counts().GetValueOrDefault("queries.territory.scanned") == 0, "Owned territory rescanned instead of inheriting changes");
        }
        Check(first.OwnedCells["loser"].SequenceEqual(new[] { 0, 1, 2, 3, 4 }), "Inherited target edit mutated an ancestor index");
        var thirdWriter = new OwnershipBuffer(second); thirdWriter.SetOwner(0, "loser"); thirdWriter.SetOwner(8, "loser");
        var third = (FrozenWorldCells)thirdWriter.Seal();
        Check(third.TryChangesFrom(first, out changed) && changed.SequenceEqual(new[] { 1, 8 }), "Composed journal did not filter changes restored to base");
        using (var metrics = RuleMetrics.Begin())
        using (new WorldExecutionContext())
        {
            var evidence = WorldExecutionContext.ChangedCells(first, third);
            Check(ReferenceEquals(evidence, WorldExecutionContext.ChangedCells(first, third)), "Request consumers recomputed identical immutable evidence");
            using (new WorldExecutionContext()) _ = WorldExecutionContext.ChangedCells(first, second);
            Check(ReferenceEquals(evidence, WorldExecutionContext.ChangedCells(first, third)), "Nested request context did not restore its parent");
            Check(metrics.Counts().GetValueOrDefault("changes.cells.reused") == 2, "Evidence cache was not shared within the request");
            using (PlanningScope.Suspend())
                Check(ReferenceEquals(evidence, WorldExecutionContext.ChangedCells(first, third)), "Immutable evidence was confused with mutable query trust");
        }
        var raw = first.ToArray(); var wrapper = Array.AsReadOnly(raw);
        raw[0] = raw[0] with { Owner = "winner" };
        Check(WorldExecutionContext.ChangedCells(wrapper, wrapper).Count == raw.Length, "Caller wrapper identity suppressed unknown changes");
        Check(WorldExecutionContext.ChangedCells(raw, raw).Count == raw.Length, "Caller array identity acquired immutable proof");
        var presented = WorldExecutionContext.CaptureCells(raw);
        raw[1] = raw[1] with { Owner = "winner" };
        Check(WorldExecutionContext.ChangedCells(presented, raw).SequenceEqual(new[] { 1 }), "Owned presentation lost in-place caller edits");
        Check(WorldExecutionContext.ChangedCells(presented, presented).Count == 0, "Stable presentation republished unchanged cells");
        var fresh = (FrozenWorldCells)FrozenWorldCells.Copy(third.ToArray());
        using (var metrics = RuleMetrics.Begin())
        using (new WorldExecutionContext())
        {
            Check(WorldExecutionContext.ChangedCells(first, fresh).SequenceEqual(new[] { 1, 8 }), "Unrelated owned snapshots failed exact fallback");
            _ = WorldExecutionContext.ChangedCells(first, fresh);
            Check(metrics.Counts().GetValueOrDefault("changes.cells.compared") == first.Count, "Owned fallback comparison was repeated");
        }
        var chain = new List<FrozenWorldCells> { first };
        for (int i = 0; i < 70; i++)
        {
            var step = new OwnershipBuffer(chain[^1]); step.SetOwner(0, i % 2 == 0 ? "winner" : "loser");
            chain.Add((FrozenWorldCells)step.Seal());
        }
        Check(!chain[^1].TryChangesFrom(first, out _), "Lineage traversal had no work bound");
        Check(WorldExecutionContext.ChangedCells(first, chain[^1]).Count == 0, "Long journal fallback failed restored ownership");

        var current = first;
        var random = new Random(1946);
        for (int iteration = 0; iteration < 160; iteration++)
        {
            _ = current.OwnedCells;
            var edit = new OwnershipBuffer(current);
            for (int n = 0; n < 4; n++) edit.SetOwner(random.Next(current.Count), random.Next(3) switch { 0 => null, 1 => "loser", _ => "winner" });
            var next = (FrozenWorldCells)edit.Seal();
            var units = world.Units.Select(u => u with { Cell = random.Next(current.Count), Owner = random.Next(2) == 0 ? "loser" : "winner" }).ToArray();
            // Spawn/despawn and ally stacks must affect targets independently of
            // the shared immutable territory index.
            if (iteration % 3 == 0) units = [];
            var queryWorld = world with { Cells = next, Units = units };
            var actual = PlanningScope.Queries(queryWorld)!.Targets;
            foreach (var faction in queryWorld.Factions)
            {
                var expected = next.Select((c, i) => (c, i)).Where(p => p.c.Owner == faction.Id).Select(p => p.i)
                    .Concat(units.Where(u => u.Owner == faction.Id).Select(u => u.Cell)).Distinct().OrderBy(i => i);
                Check(actual[faction.Id].SequenceEqual(expected), "Incremental targets differ after capture, removal, spawn or stack");
            }
            var exact = Enumerable.Range(0, first.Count).Where(i => first[i] != next[i]);
            Check(WorldExecutionContext.ChangedCells(first, next).SequenceEqual(exact), "Composed ownership evidence differs from full map comparison");
            next.Validate(queryWorld, new(queryWorld.Factions.Select(f => f.Id)));
            current = next;
        }
        var remove = new OwnershipBuffer(first);
        for (int i = 0; i < first.Count; i++) remove.SetOwner(i, "winner");
        var unified = (FrozenWorldCells)remove.Seal();
        unified.Validate(world, new() { "winner" });
        Check(!unified.OwnedCells.ContainsKey("loser"), "Removed last owner retained a stale index or validation dependency");
        var invalid = new OwnershipBuffer(unified); invalid.SetOwner(0, "unknown");
        bool rejected = false;
        try { ((FrozenWorldCells)invalid.Seal()).Validate(world, new() { "winner" }); } catch (RuleViolation) { rejected = true; }
        Check(rejected, "Inherited immutable values bypassed current owner validation");
        var malformed = first.ToArray(); malformed[0] = malformed[0] with { Environment = -1 };
        rejected = false;
        try { FrozenWorldCells.Copy(malformed); } catch (RuleViolation) { rejected = true; }
        Check(rejected, "Fresh arrays inherited immutable-value validation");
        var probe = UnretainedParent(first);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Check(!probe.Parent.IsAlive && probe.Child.Count == first.Count, "Cell lineage retained a discarded full snapshot");
        GC.KeepAlive(probe.Child);
        return checks;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Parent, FrozenWorldCells Child) UnretainedParent(FrozenWorldCells template)
    {
        var parent = (FrozenWorldCells)FrozenWorldCells.Copy(template.ToArray());
        _ = parent.OwnedCells;
        var writer = new OwnershipBuffer(parent); writer.SetOwner(0, "winner");
        return (new(parent), (FrozenWorldCells)writer.Seal());
    }
}
