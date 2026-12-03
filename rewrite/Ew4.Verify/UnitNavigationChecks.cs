using Ew4.Core;

internal static class UnitNavigationChecks
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool value, string label)
        {
            checks++;
            if (!value) throw new InvalidOperationException("Unit navigation: " + label);
        }
        var template = WorldChecks.Example();
        var unit = template.Units[1] with { Cell = 12, RemainingMovement = 6 };
        var basis = template with { Width = 5, Height = 5,
            Cells = Enumerable.Range(0, 25).Select(_ => new CellState()).ToArray(), Units = [unit] };
        var map = new HexMap(5, 5);
        var neighbors = Enumerable.Range(0, 6).Select(d => map.Neighbor(12, d)).ToArray();
        WorldState Blocked(bool allied) => basis with { Units = new[] { unit }.Concat(neighbors.Select((cell, i) => unit with
            { Id = "block." + i, Cell = cell, Owner = allied ? unit.Owner : "loser", RemainingMovement = 0 })).ToArray() };
        bool Available(WorldState world, WorldMoveRules? rules = null) => WorldActions.MovableUnits(world, unit.Owner, rules ?? new()).Contains(unit.Id);
        Check(Available(basis), "open ground allows movement");
        Check(!Available(Blocked(false)), "enemy enclosure has no landing");
        Check(Available(Blocked(true)), "allies can be crossed to reach a free landing");
        Check(!Available(Blocked(true) with { Units = Blocked(true).Units.Select(u => u.Id == unit.Id ? u with { RemainingMovement = 3 } : u).ToArray() }),
            "movement spent reaching allies does not count as a landing");
        var sea = basis with { Cells = basis.Cells.Select((c, i) => c with { Terrain = c.Terrain with { Sea = i != 12 } }).ToArray() };
        Check(!Available(sea), "land unit cannot land at sea");
        Check(Available(sea with { Units = [unit with { Transport = true }] }), "transport can enter sea");
        foreach (var inactive in new[] { unit with { RemainingMovement = 0 }, unit with { Morale = new(-3, 3, -3) },
            unit with { Combatant = unit.Combatant with { ConstructionTurns = 1 } },
            unit with { Combatant = unit.Combatant with { Health = 0 } },
            unit with { Combatant = unit.Combatant with { Profile = unit.Combatant.Profile with { Category = "fort" } } } })
            Check(!Available(basis with { Units = [inactive] }), "inactive unit cannot navigate");

        // Compare the short availability path with the full movement search under varied terrain and occupancy.
        var random = new Random(231023);
        for (int sample = 0; sample < 256; sample++)
        {
            var actor = unit with { RemainingMovement = random.Next(1, 7), Transport = sample % 3 == 0,
                Combatant = unit.Combatant with { Profile = unit.Combatant.Profile with
                    { Category = new[] { "infantry", "cavalry", "naval" }[sample % 3] } } };
            var units = new List<UnitState> { actor };
            var cells = basis.Cells.Select((c, i) => c with { Terrain = c.Terrain with
                { Active = i == actor.Cell || random.Next(6) != 0, Sea = random.Next(3) == 0,
                    TerrainCost = random.Next(1, 10), RiverEdges = (byte)random.Next(64), BridgeEdges = (byte)random.Next(64),
                    BlockedSeaEdges = (byte)random.Next(64) } }).ToArray();
            for (int cell = 0; cell < 25; cell++)
                if (cell != actor.Cell && cells[cell].Terrain.Active && random.Next(3) == 0)
                    units.Add(unit with { Id = "occupant." + cell, Cell = cell, Owner = random.Next(2) == 0 ? unit.Owner : "loser", RemainingMovement = 0 });
            var world = basis with { Cells = cells, Units = units };
            var rules = new WorldMoveRules { Search = new() { AllowOverdrawnEntry = sample % 2 == 0, BlockEnemyOccupied = sample % 7 != 0 } };
            var occupied = units.Select(u => u.Cell).ToHashSet();
            bool expected = WorldActions.Reachable(world, actor.Id, rules).Keys.Any(cell => !occupied.Contains(cell));
            Check(Available(world, rules) == expected, "matches full search " + sample);
        }
        // Layered queries share base maps only: owner, occupancy mask and air cost
        // must not erase per-unit transport, geography, remaining budget or orders.
        var orderBus = new RuleEventBus(new Dictionary<string, ExtensionSkill> {
            ["first-river"] = new() { Id = "first-river", Order = new() { Plan = "first_river" } }
        });
        var riverUnit = unit with { Combatant = unit.Combatant with { SkillSlots = [new("first-river", "river")] } };
        var moveCells = basis.Cells.Select(c => c.Terrain).ToArray();
        var originalCells = moveCells.ToArray();
        var mover = new MovementActor { Camp = "b", Category = "infantry", FullBudget = 6, Remaining = 6 };
        var noGrants = CommandOrders.MovementContext(basis, riverUnit, (moveCells, mover), orderBus);
        Check(ReferenceEquals(moveCells, noGrants.Cells) && noGrants.Actor.FreeRiverCrossings == 1,
            "no grants reuses unchanged terrain but preserves a free river crossing");
        moveCells[0] = moveCells[0] with { LandCostCap = 2 };
        var capped = CommandOrders.MovementContext(basis, riverUnit, (moveCells, mover), orderBus);
        Check(capped.Cells.All(c => c.LandCostCap == null) && moveCells[0].LandCostCap == 2
            && capped.Actor.FreeRiverCrossings == 1, "legacy land-cap clearing remains copy-on-write");
        moveCells[0] = originalCells[0];
        for (int sample = 0; sample < 192; sample++)
        {
            var profiles = new Dictionary<string, UnitLayerProfile> {
                ["air.one"] = new() { Layer = "air", MovementCost = 1 },
                ["air.three"] = new() { Layer = "air", MovementCost = 3 },
                ["composite"] = new() { Layer = "air", Occupies = ["surface", "air"], MovementCost = 2 }
            };
            var cells = basis.Cells.Select(c => c with { Terrain = c.Terrain with {
                Sea = random.Next(3) == 0, TerrainCost = random.Next(1, 9),
                LandCostCap = sample % 3 == 0 ? 2 : null,
                RiverEdges = (byte)random.Next(64), BridgeEdges = (byte)random.Next(64), BlockedSeaEdges = (byte)random.Next(64)
            } }).ToArray();
            var units = Enumerable.Range(0, 12).Select(i => unit with {
                Id = "layer." + i, Cell = i * 2, Owner = i % 4 == 0 ? "loser" : unit.Owner,
                Transport = i % 3 == 0, RemainingMovement = 1 + (i + sample) % 6,
                ExtensionMovementLimit = i % 5 == 0 ? 9 : null,
                Combatant = unit.Combatant with { Geography = i % 3 == 1, Profile = unit.Combatant.Profile with {
                    Id = new[] { "surface", "air.one", "air.three", "composite" }[i % 4],
                    Category = new[] { "infantry", "cavalry", "naval" }[i % 3],
                    SkillSlots = [] }, SkillSlots = sample % 2 == 0 ? [new("first-river", "river")] : [] }
            }).ToArray();
            var world = basis with { Cells = cells, Units = units, UnitLayers = new() { Enabled = true,
                SurfaceCapacity = 1 + sample % 2, AirCapacity = 1 + sample % 2, Profiles = profiles },
                DiplomaticRelations = sample % 3 == 0 ? [new("loser", unit.Owner, "allied")] : [] };
            var rules = new WorldMoveRules { Extensions = sample % 3 == 0 ? null : orderBus,
                Search = new() { BlockEnemyOccupied = sample % 4 != 0, AllowOverdrawnEntry = sample % 2 == 0 } };
            world.Validate();
            var expected = units.Where(u => u.Owner == unit.Owner && WorldActions.Reachable(world, u.Id, rules).Keys.Any(cell =>
                cell != u.Cell && WorldUnitLayers.HasSpace(world, u.Combatant.Profile, u.Owner, cell, u.Id))).Select(u => u.Id);
            Check(WorldActions.MovableUnits(world, unit.Owner, rules).SequenceEqual(expected), "layered full-search differential " + sample);
            var contexts = units.Select(u => WorldActions.MovementContext(world, u, rules)).ToArray();
            var ranges = units.Select(u => WorldActions.Reachable(world, u.Id, rules)).ToArray();
            using (PlanningScope.Begin(new WorldAiRules { Movement = rules }))
            {
                var query = PlanningScope.Queries(world)!;
                for (int i = 0; i < units.Length; i++)
                {
                    var actual = WorldActions.MovementContext(world, units[i], rules);
                    Check(actual.Actor == contexts[i].Actor && actual.Cells.SequenceEqual(contexts[i].Cells), "layered scoped actor/map " + sample);
                    var range = WorldActions.Reachable(world, units[i].Id, rules);
                    Check(range.Keys.SequenceEqual(ranges[i].Keys) && range.All(p => p.Value.Remaining == ranges[i][p.Key].Remaining
                        && p.Value.Path.SequenceEqual(ranges[i][p.Key].Path)), "layered scoped paths/order " + sample);
                    var saved = query.LayeredMovement(units[i]);
                    Check(ReferenceEquals(saved.Cells, query.LayeredMovement(units[i]).Cells), "base map reused " + sample);
                }
                var old = query.LayeredMovement(units[0]);
                // Uncertified callback entry invalidates the ancestor query memo.
                using (PlanningScope.Suspend()) cells[0] = cells[0] with { Terrain = cells[0].Terrain with { MinimumEntryCost = 9 } };
                var fresh = PlanningScope.Queries(world)!.LayeredMovement(units[0]);
                Check(!ReferenceEquals(old.Cells, fresh.Cells), "callback discarded layered map " + sample);
                Check(fresh.Cells.SequenceEqual(WorldActions.PrepareMovementMap(world, units[0]).Cells), "callback rebuilt current map " + sample);
            }
        }
        using (var metrics = RuleMetrics.Begin())
        {
            using (RuleMetrics.Attribute("candidate"))
            {
                basis.Validate();
                using (RuleMetrics.Attribute("scenario")) basis.Validate();
                basis.Validate();
            }
            basis.Validate();
            var counts = metrics.Counts();
            Check(counts["world.validate.calls"] == 4 && counts["world.validate.from.candidate.calls"] == 2
                && counts["world.validate.from.candidate.scenario.calls"] == 1 && counts["world.validate.from.other.calls"] == 1,
                "attribution partitions actual validations and restores nested sources");
        }
        Check(RuleMetrics.Attribute("disabled") == null && RuleMetrics.MeasureAttributed("disabled") == null,
            "disabled attribution allocates no scope");
        return checks;
    }
}
