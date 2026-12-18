using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Ew4.Core;

internal sealed record ReadyCandidateBundle(IReadOnlyDictionary<AiCandidateKind, AiUnitPlan> Plans,
    IReadOnlyDictionary<string, double>? Phases, IReadOnlyDictionary<string, long>? Counts, long Allocated);

// Only refreshed, deterministic tasks enter the queue. Official random branches
// remain demanded jobs. Dependencies wake/retire nodes from write notifications;
// taking a ready result does not rerun its planner or scan the world to verify it.
internal sealed class RoundCandidateDag
{
    internal sealed class Node(string unit, string faction, WorldAiRules rules, PlanningVersions.Certificate reads)
    {
        internal string Unit { get; } = unit;
        internal string Faction { get; } = faction;
        internal WorldAiRules Rules { get; } = rules;
        internal PlanningVersions.Certificate Reads { get; } = reads;
        internal Task<ReadyCandidateBundle>? Work;
        internal int Invalidated;
        internal bool Delivered;
        internal bool Retired;
        internal void Check() { if (Volatile.Read(ref Invalidated) != 0) throw new OperationCanceledException(); }
    }
    private readonly PlanningVersions versions;
    private readonly Dictionary<string, Node> nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<PlanningReadKey, HashSet<Node>> subscribers = new();
    private readonly List<Node> draining = new(), scratch = new();
    private int prepared, consumed;
    private string? faction;
    private bool pauseAhead;
    internal RoundCandidateDag(PlanningVersions versions)
    { this.versions = versions; versions.Changed = Changed; versions.Invalidated = AllChanged; }
    private void Changed(PlanningReadKey key)
    {
        if (!subscribers.TryGetValue(key, out var affected)) return;
        scratch.Clear(); scratch.AddRange(affected);
        foreach (var node in scratch) Retire(node, invalid: true);
    }
    private void AllChanged()
    {
        scratch.Clear(); scratch.AddRange(nodes.Values);
        foreach (var node in scratch) Retire(node, invalid: true);
    }
    private void Retire(Node node, bool invalid)
    {
        if (node.Retired) return;
        node.Retired = true;
        if (invalid) { Volatile.Write(ref node.Invalidated, 1); RuleMetrics.Count("ai.dag.invalidated"); }
        nodes.Remove(node.Unit);
        foreach (var read in node.Reads.Reads)
            if (subscribers.TryGetValue(read.Key, out var set))
            { set.Remove(node); if (set.Count == 0) subscribers.Remove(read.Key); }
        draining.Add(node);
    }
    private static void Deliver(Node node, ReadyCandidateBundle result)
    {
        if (node.Delivered) return;
        if (result.Phases != null && result.Counts != null) RuleMetrics.Merge(result.Phases, result.Counts);
        RuleMetrics.Count("ai.dag.workerAllocatedBytes", result.Allocated);
        node.Delivered = true;
    }
    internal void Drain(bool finish = false)
    {
        for (int i = draining.Count - 1; i >= 0; i--)
        {
            var node = draining[i];
            if (node.Work == null || !finish && !node.Work.IsCompleted) continue;
            try { Deliver(node, node.Work.GetAwaiter().GetResult()); }
            catch (OperationCanceledException) { RuleMetrics.Count("ai.dag.cancelledBeforeUse"); }
            catch { RuleMetrics.Count("ai.dag.unusedFailure"); }
            draining.RemoveAt(i);
        }
    }
    internal ReadyCandidateBundle? Take(WorldState world, UnitState unit, WorldAiRules rules)
    {
        Drain();
        if (!nodes.TryGetValue(unit.Id, out var node)) return null;
        if (node.Faction != world.ActiveFaction || !ReferenceEquals(node.Rules, rules) || Volatile.Read(ref node.Invalidated) != 0)
        { Retire(node, true); return null; }
        try
        {
            var result = node.Work!.GetAwaiter().GetResult();
            Deliver(node, result); Retire(node, false); consumed++;
            RuleMetrics.Count("ai.dag.consumed"); return result;
        }
        catch (OperationCanceledException) when (!RoundPlanningContext.CurrentCancellation.IsCancellationRequested)
        { Retire(node, true); return null; }
        catch (Exception) when (!RoundPlanningContext.CurrentCancellation.IsCancellationRequested)
        { Retire(node, true); return null; }
    }
    internal void PrepareCurrent(WorldState world, WorldAiRules rules, UnitState? unit,
        Func<Node, UnitState, Task<ReadyCandidateBundle>> submit)
    {
        Drain();
        if (faction != world.ActiveFaction)
        { AllChanged(); faction = world.ActiveFaction; prepared = consumed = 0; pauseAhead = false; }
        if (prepared >= 8 && consumed * 4 < prepared) pauseAhead = true;
        if (pauseAhead || unit == null || nodes.ContainsKey(unit.Id) || nodes.Count >= 1 || draining.Count >= 2
            || unit.Acted || unit.CommanderId != null || unit.Orders.Count != 0
            || !WorldAi.PureMoveQueries(world, unit, rules) || world.Factions.Any(f => f.Id == world.ActiveFaction && f.Human)) return;
        var map = new HexMap(world.Width, world.Height);
        int movement = checked(unit.RemainingMovement + 2);
        var foreign = world.Factions.Where(f => !WorldDiplomacy.Allied(world, unit.Owner, f.Id)).Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        int range = checked(unit.Combatant.MaximumRange + (rules.Movement.Extensions?.PresetRangeCeiling ?? 0));
        var queries = PlanningScope.Queries(world);
        var nearby = queries == null ? world.Units : queries.Nearby(map, unit.Cell, movement + range)
            .Concat(queries.Occupants.GetValueOrDefault(unit.Cell) ?? Array.Empty<UnitState>());
        if (nearby.Any(other => foreign.Contains(other.Owner) && map.Distance(unit.Cell, other.Cell) <= movement + range)) return;
        var reads = new List<PlanningReadKey> { new("unit", unit.Id), new("header", "turn"),
            new("state-group", "orders/unit." + unit.Id), new("state", "orders/turn/" + unit.Owner), new("economy", unit.Owner) };
        foreach (string owner in foreign) { reads.Add(new("army", owner)); reads.Add(new("army-profile", owner)); }
        int radius = Math.Max(movement, rules.Strategy.ThreatRadius);
        foreach (var block in map.Within(unit.Cell, radius, true).Select(cell => cell % world.Width / 8 + ":" + cell / world.Width / 8).Distinct())
        { reads.Add(new("region-unit", block)); reads.Add(new("ownership", block)); }
        var node = new Node(unit.Id, world.ActiveFaction, rules, versions.Capture(reads));
        nodes.Add(unit.Id, node);
        foreach (var read in node.Reads.Reads)
        {
            if (!subscribers.TryGetValue(read.Key, out var set)) subscribers.Add(read.Key, set = new());
            set.Add(node);
        }
        node.Work = submit(node, unit); prepared++;
        RuleMetrics.Count("ai.dag.prepared");
    }
    internal void Close() { AllChanged(); Drain(finish: true); }
}
