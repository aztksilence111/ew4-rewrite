using Ew4.Core;
using Ew4.Persistence;
using Ew4.Client;
using System.IO.Compression;

internal static class PlayerTerritoryPriorityChecks
{
    internal static int RunMod(string root, string package)
    {
        using var zip = ZipFile.OpenRead(package);
        byte[] Read(string path)
        {
            string relative = path.StartsWith("data/") ? "legacy/" + path[5..] : path;
            var entry = zip.GetEntry(relative);
            if (entry == null) return File.ReadAllBytes(Path.Combine(root, "rewrite/data", relative));
            using var stream = entry.Open(); using var output = new MemoryStream(); stream.CopyTo(output); return output.ToArray();
        }
        var battles = Directory.EnumerateFiles(Path.Combine(root, "rewrite/data/original"), "*.btl").Select(Path.GetFileName)
            .Concat(zip.Entries.Where(e => e.FullName.StartsWith("original/") && e.FullName.EndsWith(".btl")).Select(e => Path.GetFileName(e.FullName)))
            .Select(name => name!).Distinct(StringComparer.Ordinal);
        var content = new ClientContent(Read, battles);
        string country = content.Battle("conquest7").Factions.First(f => f.CountryId.Contains("yn")).CountryId;
        var start = content.Start("conquest7", country);
        var world = start.Session.World;
        string player = start.Session.PlayerFaction;
        string ally = world.Factions.First(f => f.Id != player && !f.Defeated).Id;
        // The opening starts before allied response choices. Establish one explicit alliance in the isolated fixture.
        world = WorldDiplomacy.Set(world, player, ally, "allied");
        var map = new HexMap(world.Width, world.Height);
        var center = world.Cells.Select((c, i) => (c, i)).First(p => p.c.Owner == player && TerritorialJurisdictions.IsCenter(p.c)
            && world.Cells.Select((site, cell) => (site, cell)).Any(q => q.site.BuildingKind == "farmland" && world.Jurisdictions!.CellCenters[q.cell] == p.i)).i;
        var district = Enumerable.Range(0, world.Cells.Count).Where(i => world.Jurisdictions!.CellCenters[i] == center).ToArray();
        int farm = district.First(i => world.Cells[i].BuildingKind == "farmland");
        var borrowed = world with { Cells = world.Cells.Select((c, i) => i == farm ? c with { Owner = ally } : c).ToArray() };
        int from = Enumerable.Range(0, 6).Select(d => map.Neighbor(center, d)).First(i => i >= 0);
        var consolidated = JurisdictionClaims.Move(borrowed, borrowed.Cells, [from, center], player);
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) throw new InvalidOperationException("Full Mod territory: " + label); }
        Check(consolidated[farm].Owner == player, "reenter actual player center consolidates allied farmland");
        var proposed = world.Cells.Select((c, i) => i == center ? c with { Owner = ally } : c).ToArray();
        var protectedCells = JurisdictionClaims.Move(world, proposed, [from, center], ally);
        Check(protectedCells[center].Owner == player && protectedCells[farm].Owner == player, "actual player center and farm resist allied AI occupation");
        using (PlanningScope.Begin(new WorldAiRules(), new(), new(), snapshots: true))
        {
            var fast = MovementOwnership.Move(borrowed, map, world.Units.Select(u => u.Cell).ToArray(), [from, center], player, new());
            Check(fast.Cells.Select(c => c.Owner).SequenceEqual(consolidated.Select(c => c.Owner)), "complete Mod optimized and ordinary district paths agree");
        }
        var restored = WorldSave.Decode(WorldSave.Encode(world with { Cells = consolidated }), world.ContentRevision);
        Check(restored.Cells[farm].Owner == player && restored.Units.Count == world.Units.Count
            && restored.ScenarioEvents.Count == world.ScenarioEvents.Count, "complete Mod units and event tree remain present through land save/reload");
        Check(Enumerable.Range(0, world.Cells.Count).Where(i => !district.Contains(i)).All(i => consolidated[i].Owner == borrowed.Cells[i].Owner), "other actual Mod districts remain unchanged");
        return checks;
    }
    internal static int Run()
    {
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) throw new InvalidOperationException("Player territory: " + label); }
        var fixture = WorldChecks.Example();
        var player = fixture.Units.Single(u => u.Owner == "winner") with { Cell = 5, RemainingMovement = 6 };
        var ally = player with { Id = "ally.army", Owner = "ally", Cell = 6 };
        var world = fixture with { Width = 5, Height = 4,
            Cells = Enumerable.Range(0, 20).Select(i => new CellState { Owner = i < 10 ? "winner" : "loser",
                BuildingKind = i is 0 or 19 ? "city" : i == 2 ? "farmland" : null,
                BuildingLevel = i is 0 or 2 or 19 ? 1 : 0 }).ToArray(), Units = [player, ally],
            Factions = fixture.Factions.Append(new FactionState { Id = "ally", Name = "友军", Camp = "b" }).ToArray(),
            Jurisdictions = new() { CenterCaptureVersion = 2, CellCenters = Enumerable.Range(0, 20).Select(i => i < 10 ? 0 : 19).ToArray(),
                Borders = [new(0, 19)] } };
        world.Validate();
        var grid = new HexMap(5, 4);
        IReadOnlyList<CellState> Move(WorldState state, int[] path, string owner)
        {
            var proposal = TerritoryClaims.Move(grid, state.Cells, state.Units.Where(u => u.Owner != owner).Select(u => u.Cell).ToArray(), path, owner);
            var result = JurisdictionClaims.Move(state, proposal, path, owner);
            using (PlanningScope.Begin(new WorldAiRules(), new(), new(), snapshots: true))
            {
                var fast = MovementOwnership.Move(state, grid, state.Units.Where(u => u.Owner != owner).Select(u => u.Cell).ToArray(), path, owner, new());
                Check(result.Select(c => c.Owner).SequenceEqual(fast.Cells.Select(c => c.Owner)), "list and ownership-buffer claims agree");
            }
            return result;
        }
        foreach (bool bilateral in new[] { false, true })
        {
            var state = bilateral ? world with { Factions = world.Factions.Select(f => f.Id == "ally" ? f with { Camp = "c" } : f).ToArray(),
                DiplomaticRelations = [new("ally", "winner", "allied")] } : world;
            var snapshot = WorldSave.Encode(state);
            var alliedCapture = Move(state, [5, 0], "ally");
            Check(alliedCapture[0].Owner == "winner" && alliedCapture[2].Owner == "winner", "AI ally cannot take player city or farmland");
            var actualAllyMove = WorldActions.Move(state with { ActiveFaction = "ally", Units = [ally with { Cell = 5 }, player with { Cell = 8 }] }, 0, ally.Id, 0).State;
            Check(actualAllyMove.Cells[0].Owner == "winner" && actualAllyMove.Units.Single(u => u.Id == ally.Id).Cell == 0,
                "AI can enter player city without changing its owner");
            var enemyCity = state with { Cells = state.Cells.Select((c, i) => i == 0 ? c with { Owner = "loser" } : c).ToArray() };
            var captured = Move(enemyCity, [5, 0], "ally");
            Check(captured[0].Owner == "ally" && captured[1].Owner == "winner" && captured[2].Owner == "winner",
                "AI ally can take enemy center while retaining player ground and farm inside that district");
            var alliedDistrict = state with { Cells = state.Cells.Select((c, i) => i < 10 ? c with { Owner = "ally" } : c).ToArray() };
            var playerCapture = Move(alliedDistrict, [5, 0], "winner");
            Check(Enumerable.Range(0, 10).All(i => playerCapture[i].Owner == "winner"), "player center occupation consolidates AI allied district including farmland and garrison ground");
            var legacyHole = state with { Cells = state.Cells.Select((c, i) => i is 1 or 2 or 3 ? c with { Owner = "ally" } : c).ToArray() };
            var repaired = Move(legacyHole, [5, 0], "winner");
            Check(repaired[1].Owner == "winner" && repaired[2].Owner == "winner", "entering own center also consolidates existing allied paint holes");
            var hostileHole = legacyHole with { Cells = legacyHole.Cells.Select((c, i) => i == 4 ? c with { Owner = "loser" } : c).ToArray() };
            Check(Move(hostileHole, [5, 0], "winner")[4].Owner == "loser", "returning to own center only consolidates allied land and cannot annex enemy-held ground");
            var traversed = Move(legacyHole, [5, 1], "winner");
            Check(traversed[1].Owner == "ally" && traversed[2].Owner == "ally", "ordinary allied ground traversal keeps its original rule");
            var port = state with { Jurisdictions = null, Cells = state.Cells.Select((c, i) => i == 0 ? c with { BuildingKind = "port" } : c).ToArray() };
            Check(Move(port, [5, 0], "ally")[0].Owner == "winner", "AI does not steal player port when jurisdictions are disabled");
            Check(snapshot.SequenceEqual(WorldSave.Encode(state)), "claims preserve input snapshot");
        }

        var fort = fixture.Units.Single(u => u.Owner == "loser") with { Cell = 1, Id = "enemy.fort",
            Combatant = fixture.Units[0].Combatant with { Health = 1, Evasion = 0, Profile = fixture.Units[0].Combatant.Profile with { Category = "fort" } } };
        var fortified = world with { Cells = world.Cells.Select((c, i) => i is 1 or 3 or 4 ? c with { Owner = "loser" } : c).ToArray(),
            Units = [fort, ally with { Cell = 6 }] };
        var painted = fortified.Cells.Select(c => c with { Owner = "ally" }).ToArray();
        Check(JurisdictionClaims.Filter(fortified, painted, "ally")[1].Owner == "loser", "living enemy fort retains its protection");
        var released = JurisdictionClaims.DestroyFort(fortified, 1, "ally");
        Check(released[1].Owner == "winner", "AI allied destruction returns fort ground to the player district controller");
        Check(released[0].Owner == "winner" && released[2].Owner == "winner", "destroyed fort cannot steal player center or farm");
        var ring = Enumerable.Range(0, 6).Select(d => grid.Neighbor(1, d)).Append(1).Where(i => i >= 0 && fortified.Jurisdictions!.CellCenters[i] == 0).ToArray();
        Check(ring.Where(i => fortified.Cells[i].BuildingKind == null).All(i => released[i].Owner == "winner"), "released ordinary ring follows player center");
        var blocking = fortified with { Units = fortified.Units.Append(player with { Id = "hostile.garrison", Owner = "loser", Cell = 3 }).ToArray() };
        Check(JurisdictionClaims.DestroyFort(blocking, 1, "ally")[3].Owner == "loser", "enemy garrison remains protected after allied fort destruction");
        var attacker = ally with { Cell = 6, Combatant = ally.Combatant with { AttackBonus = 10000,
            Profile = ally.Combatant.Profile with { AttackBands = [new(0, 9)] } } };
        attacker = attacker with { Combatant = attacker.Combatant with { Profile = attacker.Combatant.Profile with {
            DamageMultipliers = new Dictionary<string, float> { ["infantry"] = 1, ["fort"] = 1 } } } };
        var battle = fortified with { ActiveFaction = "ally", Units = [attacker, fort] };
        var killed = WorldBattle.Attack(battle, battle.Revision, attacker.Id, fort.Id, new WorldBattleRules {
            CheckFactionSurvival = false, ResolveIgnition = false, RecalculateLocalMorale = false,
            InstallationDestructionProbability = 0, KillMoraleProbability = 0, SuppressionProbability = 0, KillDialogueProbability = 0 }).State;
        Check(killed.Units.All(u => u.Id != fort.Id) && killed.Cells[1].Owner == "winner", "real allied combat removal applies player district priority");
        Check(killed.Units.Single(u => u.Id == attacker.Id).Owner == "ally", "fort destruction never transfers allied army ownership");
        var saved = WorldSave.Decode(WorldSave.Encode(killed), killed.ContentRevision);
        Check(saved.Cells[1].Owner == "winner" && saved.RandomState == killed.RandomState && saved.AiRandomState == killed.AiRandomState,
            "repaired territory and both random states survive save/reload");
        var adjacentDistrict = fortified with { Cells = fortified.Cells.Select((c, i) => i == 0 ? c with { Owner = "loser" }
            : i == 19 ? c with { Owner = "ally" } : c).ToArray() };
        Check(JurisdictionClaims.DestroyFort(adjacentDistrict, 1, "ally")[1].Owner == "ally", "AI fort capture outside player-controlled district retains original recipient");
        var noDistrict = fortified with { Jurisdictions = null };
        Check(ReferenceEquals(JurisdictionClaims.DestroyFort(noDistrict, 1, "ally"), noDistrict.Cells), "disabled jurisdictions keep existing fort-destruction behavior");
        var aiOnly = world with { Factions = world.Factions.Select(f => f with { Human = false }).ToArray() };
        Check(Move(aiOnly, [5, 0], "ally")[0].Owner == "ally", "AI-only allied city capture keeps existing symmetric rule");
        var humanBoth = world with { Factions = world.Factions.Select(f => f.Id == "ally" ? f with { Human = true } : f).ToArray() };
        Check(Move(humanBoth, [5, 0], "ally")[0].Owner == "ally", "two human allies have equal priority");
        return checks;
    }
}
