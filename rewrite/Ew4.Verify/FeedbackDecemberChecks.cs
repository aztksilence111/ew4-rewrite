using Ew4.Core;
using Ew4.Persistence;

internal static class FeedbackDecemberChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok, string label) { checks++; if (!ok) throw new Exception(label); }
        var basis = WorldChecks.Example();
        var ai = new WorldAiRules { Tactics = LegacyAiTactics.Rules(), ExperienceLevels = new Dictionary<string, int> { ["0"] = 0 } };
        foreach (bool mirror in new[] { false, true })
        foreach (string behavior in new[] { "0", "1" })
        foreach (bool layered in new[] { false, true })
        {
            int Cell(int index) => mirror ? 62 - index : index;
            var ship = basis.Units[1] with { Cell = Cell(31), RemainingMovement = 4, Behavior = behavior,
                Combatant = basis.Units[1].Combatant with { AtSea = true,
                    Profile = basis.Units[1].Combatant.Profile with { Category = "naval", Grade = "0", Movement = 4 } } };
            var enemy = basis.Units[0] with { Cell = Cell(40), Combatant = ship.Combatant };
            var world = basis with { Width = 21, Height = 3, Units = [ship, enemy],
                UnitLayers = new UnitLayerRules { Enabled = layered },
                Cells = Enumerable.Range(0, 63).Select(i => new CellState { Terrain = new() { Sea = true },
                    Owner = i == ship.Cell ? "winner" : i == enemy.Cell ? "loser" : null }).ToArray() };
            var bytes = WorldSave.Encode(world);
            Check(WorldAi.TacticalMoveCandidates(world, ship.Id, ai).All(c => c.Action.TargetId != null), "empty sea gives no stand-alone capture candidate");
            var plan = WorldAi.PlanUnit(world, ship.Id, ai);
            var command = plan.Candidates[AiPlanning.Best(plan.Candidates)].Action;
            int destination = command switch { AiStrategicCommand s => s.Destination, AiMoveCommand m => m.Destination, _ => -1 };
            Check(destination >= 0 && new HexMap(21, 3).Distance(destination, enemy.Cell) < new HexMap(21, 3).Distance(ship.Cell, enemy.Cell),
                "ship advances toward distant enemy on either side, behavior=" + behavior + ", layered=" + layered);
            Check(bytes.SequenceEqual(WorldSave.Encode(world)), "planning preserves source world and both random streams");
            var restored = WorldSave.Decode(bytes, world.ContentRevision);
            Check(plan.Candidates.SequenceEqual(WorldAi.PlanUnit(restored, ship.Id, ai).Candidates), "naval decision survives save reload");
            var idle = world with { Units = [ship], Cells = world.Cells.Select(c => c with { Owner = c.Owner == "loser" ? null : c.Owner }).ToArray() };
            var idlePlan = WorldAi.PlanUnit(idle, ship.Id, ai);
            Check(idlePlan.Candidates[AiPlanning.Best(idlePlan.Candidates)].Action is AiHoldCommand, "ship holds when no enemy objective exists");
            var close = world with { Units = [ship, enemy with { Cell = Cell(34) }] };
            Check(WorldAi.TacticalMoveCandidates(close, ship.Id, ai).Any(c => c.Action.TargetId == enemy.Id), "naval move-and-fire remains available");
        }
        var land = basis with { Width = 21, Height = 3,
            Units = [basis.Units[1] with { Cell = 31, RemainingMovement = 4, Combatant = basis.Units[1].Combatant with { Profile = basis.Units[1].Combatant.Profile with { Grade = "0" } } },
                basis.Units[0] with { Cell = 41, Combatant = basis.Units[0].Combatant with { Profile = basis.Units[0].Combatant.Profile with { Grade = "0" } } }],
            Cells = Enumerable.Range(0, 63).Select(i => new CellState { Owner = i == 31 ? "winner" : i == 41 ? "loser" : null }).ToArray() };
        var move = WorldAi.TacticalMoveCandidates(land, land.Units[0].Id, ai).Single(c => c.Action.TargetId == null);
        Check(new HexMap(21, 3).Distance(move.Action.Destination, 41) < new HexMap(21, 3).Distance(31, 41), "equal land capture value favors enemy front over low identifiers");

        var surrender = DemandDiplomacy.Initialize(basis with { Factions = basis.Factions.Select(f => f.Id == "winner" ? f with { Resources = new(10000, 10000, 0) } : f)
                .Append(new FactionState { Id = "third", Name = "third", Camp = "c" }).ToArray(),
            Cells = basis.Cells.Select((c, i) => i == 0 ? c with { BuildingKind = "city", BuildingLevel = 1 }
                : i == 2 ? c with { InstallationKind = "trench" } : i == 4 ? c with { Owner = "third" } : c).ToArray(),
            Units = basis.Units.Append(basis.Units[1] with { Id = "third.unit", Owner = "third", Cell = 3 }).ToArray() });
        var before = WorldSave.Encode(surrender);
        var offer = new RecruitmentOffer { Id = "unit", Template = basis.Units[0].Combatant, Cost = new(100, 100, 0) };
        var after = PaidSurrender.Demand(surrender, surrender.Revision, "winner", "loser", [offer]).State;
        for (int i = 0; i < surrender.Cells.Count; i++)
            Check(after.Cells[i].Owner == (surrender.Cells[i].Owner == "loser" ? "winner" : surrender.Cells[i].Owner), "all land transfers by current owner: " + i);
        Check(after.Units.Any(u => u.Id == "third.unit" && u.Owner == "third") && after.Cells[4].Owner == "third", "third party units and territory survive");
        Check(before.SequenceEqual(WorldSave.Encode(surrender)), "surrender preserves input");
        var loaded = WorldSave.Decode(WorldSave.Encode(after), after.ContentRevision);
        Check(loaded.Cells.Select(c => c.Owner).SequenceEqual(after.Cells.Select(c => c.Owner)), "complete territory transfer survives save reload");
        return checks;
    }
}
