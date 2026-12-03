using Ew4.Core;
using Ew4.Persistence;

internal static class AlliedDistrictCaptureChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string label) { checks++; if (!value) throw new InvalidOperationException(label); }
        var fixture = WorldChecks.Example();
        var cells = Enumerable.Range(0, 20).Select(i => new CellState {
            Owner = i is 1 or 2 or 3 or 4 or 7 or 14 ? "ally" : "loser",
            BuildingKind = i is 0 or 19 ? "city" : i == 2 ? "farmland" : i == 3 ? "industry" : null,
            BuildingLevel = i is 0 or 19 or 2 or 3 ? 1 : 0 }).ToArray();
        var own = fixture.Units.Single(u => u.Owner == "winner") with { Cell = 5, RemainingMovement = 4 };
        var ally = own with { Id = "allied-army", Owner = "ally", Cell = 1 };
        var fort = ally with { Id = "allied-fort", Cell = 4,
            Combatant = ally.Combatant with { Profile = ally.Combatant.Profile with { Category = "fort" } } };
        var enemy = fixture.Units.Single(u => u.Owner == "loser") with { Cell = 7 };
        var world = fixture with { Width = 5, Height = 4, Cells = cells,
            Factions = fixture.Factions.Append(new FactionState { Id = "ally", Name = "友军", Camp = "b" }).ToArray(),
            Units = [own, ally, fort, enemy], Jurisdictions = new() { CenterCaptureVersion = 2,
                CellCenters = Enumerable.Range(0, 20).Select(i => i < 10 ? 0 : 19).ToArray(), Borders = [new(0, 19)] } };
        world.Validate();
        byte[] original = WorldSave.Encode(world);
        var proposed = cells.Select((c, i) => i == 0 ? c with { Owner = "winner" } : c).ToArray();
        var transferred = JurisdictionClaims.Move(world, proposed, [5, 0], "winner");
        foreach (int cell in new[] { 0, 1, 2, 3, 4 })
            Check(transferred[cell].Owner == "winner", "Captured center must consolidate allied ground, facilities and garrisons: " + cell);
        Check(transferred[7].Owner == "ally", "Hostile occupation still blocks passive transfer");
        Check(transferred[14].Owner == "ally", "Neighboring district allied territory is unchanged");
        Check(world.Units.Single(u => u.Id == ally.Id).Owner == "ally" && world.Units.Single(u => u.Id == fort.Id).Owner == "ally",
            "District land transfer does not transfer allied armies");
        var moved = WorldActions.Move(world, world.Revision, own.Id, 0).State;
        Check(moved.Cells[1].Owner == "winner" && moved.Cells[2].Owner == "winner" && moved.Cells[4].Owner == "winner",
            "Actual movement commit consolidates allied district colors");
        Check(moved.Units.Single(u => u.Id == ally.Id).Owner == "ally" && moved.Units.Single(u => u.Id == fort.Id).Owner == "ally",
            "Actual capture settlement preserves allied armies and fort owners");
        var restored = WorldSave.Decode(WorldSave.Encode(moved), moved.ContentRevision);
        Check(WorldSave.Encode(moved).SequenceEqual(WorldSave.Encode(restored)), "Consolidated district survives save roundtrip");
        var ordinary = JurisdictionClaims.Move(world, cells.Select((c, i) => i == 1 ? c with { Owner = "winner" } : c).ToArray(), [5, 1], "winner");
        Check(ordinary[1].Owner == "ally" && ordinary[2].Owner == "ally", "Ordinary traversal of allied land does not annex a district");
        var bilateral = world with { Factions = world.Factions.Select(f => f.Id == "ally" ? f with { Camp = "c" } : f).ToArray(),
            DiplomaticRelations = [new("ally", "winner", "allied")] };
        bilateral.Validate();
        var bilateralTransfer = JurisdictionClaims.Move(bilateral, proposed, [5, 0], "winner");
        Check(bilateralTransfer[1].Owner == "winner" && bilateralTransfer[2].Owner == "winner" && bilateralTransfer[4].Owner == "winner",
            "Explicit allied relations work across different camp IDs");
        using (PlanningScope.Begin(new WorldAiRules(), new(), new(), snapshots: true))
        {
            var fast = MovementOwnership.Move(world, new(5, 4), world.Units.Select(u => u.Cell).ToArray(), [5, 0], "winner", new());
            foreach (int cell in new[] { 0, 1, 2, 3, 4, 7, 14 })
                Check(fast.Cells[cell].Owner == transferred[cell].Owner, "Owned-buffer capture and ordinary capture agree: " + cell);
        }
        Check(original.SequenceEqual(WorldSave.Encode(world)), "District capture must preserve input snapshot");
        return checks;
    }
}
