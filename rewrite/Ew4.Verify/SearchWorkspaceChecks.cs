using Ew4.Core;

internal static class SearchWorkspaceChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value) { checks++; if (!value) throw new InvalidOperationException("Distance workspace regression"); }
        var random = new Random(20261024);
        for (int sample = 0; sample < 80; sample++)
        {
            var map = new HexMap(1 + random.Next(12), 1 + random.Next(10));
            var cells = Enumerable.Range(0, map.Count).Select(i => new MovementCell {
                Active = random.Next(6) != 0, Sea = random.Next(3) == 0, TerrainCost = 1 + random.Next(8),
                RiverEdges = (byte)random.Next(64), BridgeEdges = (byte)random.Next(64),
                BlockedSeaEdges = (byte)random.Next(64), OccupantCamp = i % 7 == 0 ? "other" : null }).ToArray();
            var actor = new MovementActor { Category = sample % 3 == 0 ? "naval" : "cavalry", Camp = "self",
                Transport = sample % 2 == 0, Geography = sample % 5 == 0, FullBudget = 9, Remaining = 5 };
            var rules = new MovementRules { AllowOverdrawnEntry = sample % 4 == 0,
                AllowFirstStepOverdraw = sample % 3 != 0, BlockEnemyOccupied = sample % 5 != 0 };
            int[] targets = [map.Count - 1, 0, map.Count - 1, random.Next(map.Count)];
            var expected = Reference(map, cells, targets, actor, rules);
            var actual = Movement.DistancesTo(map, cells, targets, actor, rules);
            Check(actual.SequenceEqual(expected));
            for (int origin = 0; origin < map.Count; origin++)
            {
                var requested = Enumerable.Range(0, map.Count).Where(i => (i + origin) % 3 == 0).ToArray();
                var bounded = Movement.DistancesForAdvance(map, cells, targets, actor, rules, origin, requested);
                Check(bounded.All(p => (p.Key == origin || requested.Contains(p.Key)) && expected.TryGetValue(p.Key, out long cost) && cost == p.Value));
                Check(bounded.TryGetValue(origin, out long source) == expected.ContainsKey(origin));
                Check(requested.All(i => !expected.TryGetValue(i, out long cost) || expected.ContainsKey(origin) && cost >= source
                    || bounded.TryGetValue(i, out long found) && found == cost));
            }
            Check(actual.Keys.SequenceEqual(expected.Keys) && actual.Values.SequenceEqual(expected.Values));
            Check(!actual.TryGetValue(-1, out _) && !actual.ContainsKey(map.Count));
            var captured = actual.ToArray();
            // Keep the first result alive while many different-sized heap leases finish.
            for (int repeat = 0; repeat < 8; repeat++) Movement.DistancesTo(map, cells, [random.Next(map.Count)], actor, rules);
            Check(actual.SequenceEqual(captured));
            cells[0] = cells[0] with { OccupantCamp = "self", Sea = false, Active = true };
            Check(Movement.DistancesTo(map, cells, targets, actor, rules).SequenceEqual(Reference(map, cells, targets, actor, rules)));
        }
        var nestedMap = new HexMap(5, 4);
        var nestedCells = Enumerable.Range(0, nestedMap.Count).Select(_ => new MovementCell()).ToArray();
        var walker = new MovementActor { Camp = "self", FullBudget = 6, Remaining = 6 };
        var nested = new NestedCells(nestedCells, () => {
            Check(Movement.DistancesTo(nestedMap, nestedCells, [19], walker)[0] > 0);
        });
        Check(Movement.DistancesTo(nestedMap, nested, [0], walker).SequenceEqual(Reference(nestedMap, nestedCells, [0], walker, new())));
        var savedAdvance = Movement.DistancesForAdvance(nestedMap, nestedCells, [19], walker, new(), 0, [1, 2, 3, 19]);
        var savedEntries = savedAdvance.ToArray();
        var boundedNested = new NestedCells(nestedCells, () => {
            Check(Movement.DistancesForAdvance(nestedMap, nestedCells, [0], walker, new(), 19, [0, 1, 18]).ContainsKey(19));
        });
        Check(Movement.DistancesForAdvance(nestedMap, boundedNested, [19], walker, new(), 0, [1, 2, 3, 19]).SequenceEqual(savedEntries));
        Check(savedAdvance.SequenceEqual(savedEntries));
        var invalid = nestedCells.ToArray(); invalid[0] = new() { TerrainCost = 0 };
        try { Movement.DistancesTo(nestedMap, invalid, [0], walker); throw new InvalidOperationException("Invalid entry accepted"); }
        catch (RuleViolation error) { Check(error.Code == "movement.configuration"); }
        Check(Movement.DistancesTo(nestedMap, nestedCells, [0], walker).Count == nestedMap.Count);
        for (int sample = 0; sample < 256; sample++)
        {
            var map = new HexMap(1 + random.Next(24), 1 + random.Next(20));
            var cells = Enumerable.Range(0, map.Count).Select(i => new MovementCell {
                Active = random.Next(8) != 0, Sea = random.Next(3) == 0, TerrainCost = 1 + random.Next(12),
                MinimumEntryCost = random.Next(5), LandCostCap = sample % 4 == 0 ? 2 : null,
                RiverEdges = (byte)random.Next(64), BridgeEdges = (byte)random.Next(64),
                BlockedSeaEdges = (byte)random.Next(64), OccupantCamp = i % 7 == 0 ? "other" : null }).ToArray();
            var actor = walker with { Category = new[] { "infantry", "cavalry", "naval" }[sample % 3],
                Transport = sample % 2 == 0, Geography = sample % 5 == 0, FullBudget = 30, Remaining = sample % 31 };
            var rules = new MovementRules { AllowOverdrawnEntry = sample % 4 == 0,
                AllowFirstStepOverdraw = sample % 3 != 0, BlockEnemyOccupied = sample % 5 != 0 };
            int origin = random.Next(map.Count);
            var expected = ReferenceReachable(map, cells, origin, actor, rules);
            var actual = Movement.Reachable(map, cells, origin, actor, rules);
            Check(actual.Keys.SequenceEqual(expected.Keys));
            foreach (var pair in expected)
                Check(actual[pair.Key].Remaining == pair.Value.Remaining && actual[pair.Key].Path.SequenceEqual(pair.Value.Path));
            var captured = actual.Select(p => (p.Key, p.Value.Remaining, Path: p.Value.Path.ToArray())).ToArray();
            Movement.Reachable(nestedMap, nestedCells, 0, walker);
            Check(captured.All(p => actual[p.Key].Remaining == p.Remaining && actual[p.Key].Path.SequenceEqual(p.Path)));
        }
        // Grow the pooled heap, then reenter and fail searches while an earlier
        // result remains alive. Neither a lease nor parent links may escape.
        var largeMap = new HexMap(128, 128);
        var largeCells = Enumerable.Repeat(new MovementCell(), largeMap.Count).ToArray();
        var largeActor = walker with { FullBudget = 600, Remaining = 600 };
        var large = Movement.Reachable(largeMap, largeCells, 8256, largeActor);
        var referenceLarge = ReferenceReachable(largeMap, largeCells, 8256, largeActor, new());
        Check(large.Keys.SequenceEqual(referenceLarge.Keys));
        Check(referenceLarge.All(p => large[p.Key].Remaining == p.Value.Remaining && large[p.Key].Path.SequenceEqual(p.Value.Path)));
        var reentrant = new NestedCells(nestedCells, () => Check(Movement.Reachable(largeMap, largeCells, 0, largeActor).Count == largeMap.Count));
        Check(Movement.Reachable(nestedMap, reentrant, 0, walker).Keys.SequenceEqual(ReferenceReachable(nestedMap, nestedCells, 0, walker, new()).Keys));
        try { Movement.Reachable(nestedMap, invalid, 0, walker); throw new InvalidOperationException("Invalid entry accepted"); }
        catch (RuleViolation error) { Check(error.Code == "movement.configuration"); }
        Check(large[largeMap.Count - 1].Path.SequenceEqual(referenceLarge[largeMap.Count - 1].Path));
        return checks;
    }

    private static IReadOnlyDictionary<int, ReachableCell> ReferenceReachable(HexMap map, IReadOnlyList<MovementCell> cells,
        int origin, MovementActor actor, MovementRules rules)
    {
        if (!cells[origin].CanTraverse()) return new Dictionary<int, ReachableCell>();
        actor = Movement.AtOrigin(actor, cells[origin]);
        var remaining = new Dictionary<int, int> { [origin] = actor.Remaining };
        var parents = new Dictionary<int, int>();
        var queue = new SortedSet<(int Negative, int Cell)> { (-actor.Remaining, origin) };
        while (queue.Count > 0)
        {
            var current = queue.Min; queue.Remove(current); int budget = -current.Negative;
            if (remaining[current.Cell] != budget || budget <= 0) continue;
            for (int d = 0; d < 6; d++)
            {
                int next = map.Neighbor(current.Cell, d); if (next < 0) continue;
                int? cost = Movement.EntryCost(cells[current.Cell], cells[next], (d + 3) % 6, actor, rules);
                if (!Movement.CanEnter(cost, budget, current.Cell == origin, rules)) continue;
                int rest = checked(budget - cost!.Value);
                if (remaining.TryGetValue(next, out int old) && old >= rest) continue;
                remaining[next] = rest; parents[next] = current.Cell; queue.Add((-rest, next));
            }
        }
        return remaining.ToDictionary(p => p.Key, p => {
            int key = p.Key; var path = new List<int> { key };
            while (key != origin) { key = parents[key]; path.Add(key); }
            path.Reverse(); return new ReachableCell(p.Key, p.Value, path);
        });
    }

    private sealed class NestedCells(MovementCell[] cells, Action search) : IReadOnlyList<MovementCell>
    {
        private bool called;
        public MovementCell this[int index] { get { if (!called) { called = true; search(); } return cells[index]; } }
        public int Count => cells.Length;
        public IEnumerator<MovementCell> GetEnumerator() => ((IEnumerable<MovementCell>)cells).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static IReadOnlyDictionary<int, long> Reference(HexMap map, IReadOnlyList<MovementCell> cells,
        IReadOnlyList<int> targets, MovementActor actor, MovementRules rules)
    {
        var result = new Dictionary<int, long>();
        var queue = new SortedSet<(long Cost, int Cell)>();
        foreach (int cell in targets)
            if (cells[cell].Active) { result[cell] = 0; queue.Add((0, cell)); }
        while (queue.Count > 0)
        {
            var current = queue.Min; queue.Remove(current);
            if (result[current.Cell] != current.Cost) continue;
            for (int direction = 0; direction < 6; direction++)
            {
                int previous = map.Neighbor(current.Cell, direction);
                if (previous < 0 || !cells[previous].Active) continue;
                int? cost = Movement.EntryCost(cells[previous], cells[current.Cell], direction, actor, rules);
                if (!cost.HasValue || cost.Value > actor.FullBudget && !rules.AllowOverdrawnEntry && !rules.AllowFirstStepOverdraw) continue;
                long total = checked(current.Cost + cost.Value);
                if (result.TryGetValue(previous, out long old) && old <= total) continue;
                result[previous] = total; queue.Add((total, previous));
            }
        }
        return result;
    }
}
