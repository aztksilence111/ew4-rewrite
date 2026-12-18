using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Ew4.Core;

// A relaxed forward field is prepared once for a repeatedly queried origin.
// Every real edge is present at no greater cost: ignore occupants, allow all
// budgets and lower terrain/coast/river costs. Its distances supply a consistent
// lower bound to reverse A*, never an executable route or an AI decision.
internal sealed class NavigationPotentials
{
    private sealed record Policy(int Width, int Height, bool Naval, bool Transport, int LandCost, int SeaCost);
    private sealed record Graph(int Id, int Width, int Height, MovementCell[] Cells, MovementActor Actor, MovementRules Rules);
    private readonly ConditionalWeakTable<MovementCell[], Dictionary<Policy, Graph>> sources = new();
    private readonly List<Graph> graphs = new();
    private readonly Dictionary<(int Graph, int Origin), long[]> fields = new();
    private readonly Queue<(int Graph, int Origin)> fieldOrder = new();
    private readonly object gate = new();
    private int sequence;
    internal Func<int, long>? For(HexMap map, MovementCell[] cells, MovementActor actor, MovementRules rules,
        int origin, IReadOnlyCollection<int> landings)
    {
        long[] distances;
        lock (gate)
        {
            var policy = new Policy(map.Width, map.Height, actor.Category == "naval", actor.Transport, rules.BaseLandCost, rules.SeaCost);
            var known = sources.GetOrCreateValue(cells);
            if (!known.TryGetValue(policy, out var graph))
            {
                graph = graphs.FirstOrDefault(candidate => candidate.Width == map.Width && candidate.Height == map.Height
                    && candidate.Actor.Category == (policy.Naval ? "naval" : "cavalry")
                    && candidate.Actor.Transport == policy.Transport && candidate.Rules.BaseLandCost == policy.LandCost
                    && candidate.Rules.SeaCost == policy.SeaCost && Matches(candidate.Cells, cells, policy.LandCost));
                if (graph == null)
                {
                    var relaxed = new MovementCell[cells.Length];
                    for (int i = 0; i < relaxed.Length; i++)
                    {
                        var cell = cells[i];
                        int cost = Math.Min(cell.TerrainCost, rules.BaseLandCost);
                        relaxed[i] = cell.OccupantCamp == null && cell.TerrainCost == cost ? cell : cell with { OccupantCamp = null, TerrainCost = cost };
                    }
                    graph = new(++sequence, map.Width, map.Height, relaxed, new MovementActor { Camp = "self", Category = policy.Naval ? "naval" : "cavalry",
                        Transport = policy.Transport, FullBudget = 1, Remaining = 1 },
                        rules with { BlockEnemyOccupied = false, AllowFirstStepOverdraw = true, AllowOverdrawnEntry = true });
                    if (graphs.Count == 8) graphs.RemoveAt(0);
                    graphs.Add(graph); RuleMetrics.Count("ai.potentials.graphPrepared");
                }
                known.Add(policy, graph);
            }
            var key = (graph.Id, origin);
            if (!fields.TryGetValue(key, out distances!))
            {
                int nearest = 9;
                foreach (var field in fields)
                {
                    if (field.Key.Graph != graph.Id || field.Value[origin] < 0) continue;
                    int distance = map.Distance(field.Key.Origin, origin);
                    if (distance >= nearest) continue;
                    nearest = distance; distances = field.Value;
                }
                if (distances != null) RuleMetrics.Count("ai.potentials.nearbyAnchorReuse");
                else
                {
                    using var phase = RuleMetrics.Measure("ai.potentials.prepare");
                    var field = Movement.DistancesFrom(map, graph.Cells, origin, graph.Actor, graph.Rules);
                    distances = Enumerable.Repeat(-1L, map.Count).ToArray();
                    foreach (var pair in field) distances[pair.Key] = pair.Value;
                    RuleMetrics.Count("ai.potentials.originSolved");
                }
                fields.Add(key, distances); fieldOrder.Enqueue(key);
                while (fields.Count > 128) fields.Remove(fieldOrder.Dequeue());
            }
            else RuleMetrics.Count("ai.potentials.originReused");
        }
        long radius = 0;
        foreach (int cell in landings)
        {
            if (distances[cell] < 0) return null; // arbitrary external request: use the original heuristic
            radius = Math.Max(radius, distances[cell]);
        }
        if (distances[origin] < 0) return null;
        RuleMetrics.Count("ai.potentials.goalUses");
        return cell => distances[cell] < 0 ? long.MaxValue : Math.Max(0, distances[cell] - radius);
    }
    private static bool Matches(MovementCell[] relaxed, MovementCell[] actual, int landCost)
    {
        if (relaxed.Length != actual.Length) return false;
        for (int i = 0; i < actual.Length; i++)
        {
            var a = actual[i]; var b = relaxed[i];
            if (a.Active != b.Active || a.Barrier != b.Barrier || a.Sea != b.Sea || Math.Min(a.TerrainCost, landCost) != b.TerrainCost
                || a.MinimumEntryCost != b.MinimumEntryCost || a.LandCostCap != b.LandCostCap
                || a.BlockedSeaEdges != b.BlockedSeaEdges || a.RiverEdges != b.RiverEdges || a.BridgeEdges != b.BridgeEdges) return false;
        }
        return true;
    }
}
