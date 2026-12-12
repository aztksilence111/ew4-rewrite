using Ew4.Core;
using Ew4.Client;
using Ew4.Persistence;
using System.IO.Compression;

internal static class ImmediateMoraleChecks
{
    internal sealed record Report(int Checks, IReadOnlyList<string> Errors);
    public static Report Run(string root, string output, string? mod = null)
    {
        int checks = 0; var errors = new List<string>();
        void Check(bool pass, string label) { checks++; if (!pass) errors.Add(label); }
        var basis = WorldChecks.Example(); var map = new HexMap(7, 7);
        foreach (int center in new[] { 24, 31 }) foreach (int direction in Enumerable.Range(0, 6))
        foreach (bool surround in new[] { false, true })
        {
            int destination = map.Neighbor(center, direction), opposite = map.Neighbor(center, (direction + 3) % 6);
            int origin = map.Neighbor(destination, direction);
            var target = basis.Units[0] with { Cell = center };
            var mover = basis.Units[1] with { Cell = origin, RemainingMovement = 6 };
            var sides = (surround ? Enumerable.Range(0, 6).Where(d => d != direction).Select(d => map.Neighbor(center, d))
                : new[] { opposite }).Select((cell, i) => mover with { Id = "side." + i, Cell = cell }).ToArray();
            var state = basis with { Width = 7, Height = 7,
                Cells = Enumerable.Range(0, 49).Select(i => new CellState { Owner = i == center ? "loser" : "winner" }).ToArray(),
                Units = new[] { target, mover }.Concat(sides).ToArray(),
                Factions = basis.Factions.Select(f => f.Id == "winner" ? f with { Resources = new(1000, 1000, 1000),
                    Recruitment = new Dictionary<string, RecruitmentGrant> { ["rifle"] = new() } } : f).ToArray() };
            int expected = surround ? 2 : 1;
            void Morale(WorldState world, string label)
            {
                var actual = world.Units.Single(u => u.Id == target.Id);
                Check(WorldTurns.LocalPenalty(world, map, center, target.Owner) == expected, label + " geometry");
                Check(actual.LocalPenalty == expected && actual.Morale.Effective == -expected && actual.Combatant.Morale == -expected,
                    label + " immediate morale at " + center + "/" + direction);
                var restored = WorldSave.Decode(WorldSave.Encode(world), world.ContentRevision).Units.Single(u => u.Id == target.Id);
                Check(restored.Morale == actual.Morale && restored.LocalPenalty == actual.LocalPenalty, label + " save/load");
            }
            byte[] before = WorldSave.Encode(state);
            var moved = WorldActions.Move(state, state.Revision, mover.Id, destination).State;
            Morale(moved, "move");
            var recruitment = state with { Units = state.Units.Where(u => u.Id != mover.Id).ToArray() };
            var offer = new RecruitmentOffer { Id = "rifle", Template = mover.Combatant, Building = BuildingRequirement.Any, Cost = new(7, 3, 0) };
            var recruited = WorldActions.Recruit(recruitment, recruitment.Revision, destination, "new.rifle", offer).State;
            Morale(recruited, "recruit");
            var aiRecruited = WorldAi.ExecuteProduction(recruitment, new(recruitment.Revision, recruitment.AiRandomState, recruitment.AiRandomState,
                "recruit", new AiRecruitCommand(recruitment.Revision, destination, offer.Id, "ai.rifle")),
                new() { Offers = new Dictionary<string, RecruitmentOffer> { [offer.Id] = offer } }, new()).State;
            Morale(aiRecruited, "AI recruit");
            var occupied = state with { Units = state.Units.Select(u => u.Id == mover.Id ? u with { Cell = destination } : u).ToArray() };
            Morale(WorldActions.RelocateAndRecruit(occupied, occupied.Revision, mover.Id, origin, "relocated.rifle", offer).State, "relocate and recruit");
            var disbanded = WorldDisband.Execute(recruited, recruited.Revision, "new.rifle", new()
            {
                Enabled = true, PlayerFaction = "winner", RecruitmentCosts = new Dictionary<string, Resources> { [mover.Combatant.Profile.Id] = offer.Cost }
            }).State;
            Check(disbanded.Units.Single(u => u.Id == target.Id).Morale.Effective == (surround ? -1 : 0),
                "disband immediately releases local pressure");
            Check(recruited.Units.Single(u => u.Id == "new.rifle").Acted && recruited.Units.Single(u => u.Id == "new.rifle").RemainingMovement == 0,
                "new unit keeps spent action");
            Check(recruited.Factions.Single(f => f.Id == "winner").Resources == new Resources(993, 997, 1000), "recruitment still charges once");
            var spawn = new ScenarioEffect { Type = "unit_spawn", Faction = "winner", Unit = "new.reinforcement", Cells = [destination],
                UnitTemplate = new(mover.Combatant, mover.Support) };
            var eventWorld = recruitment with { ScenarioPlayerFaction = "winner", ScenarioEvents = [new() { Id = "reinforce", Effects = [spawn] }] };
            var spawned = ScenarioRules.Evaluate(eventWorld).State;
            Morale(spawned, "scenario spawn");
            var removed = ScenarioRules.Evaluate(spawned with { ScenarioEvents = spawned.ScenarioEvents.Append(new ScriptedScenarioEvent
            {
                Id = "remove.reinforcement", Effects = [new() { Type = "unit_remove", Faction = "winner", Unit = "new.reinforcement" }]
            }).ToArray() }).State;
            Check(removed.Units.Single(u => u.Id == target.Id).Morale.Effective == (surround ? -1 : 0), "event removal immediately releases pressure");
            Check(before.SequenceEqual(WorldSave.Encode(state)), "input world preserved");
            Check(moved.RandomState == state.RandomState && recruited.RandomState == state.RandomState && spawned.RandomState == state.RandomState,
                "refresh does not consume randomness");
        }
        // A movement-triggered reinforcement arrives after the movement's initial local refresh.
        {
            int center = 24, destination = map.Neighbor(center, 0), origin = map.Neighbor(destination, 0), opposite = map.Neighbor(center, 3);
            var target = basis.Units[0] with { Cell = center };
            var mover = basis.Units[1] with { Cell = origin, RemainingMovement = 6 };
            var state = basis with { Width = 7, Height = 7,
                Cells = Enumerable.Range(0, 49).Select(i => new CellState { Owner = i == center ? "loser" : "winner" }).ToArray(),
                Units = [target, mover], ScenarioPlayerFaction = "winner",
                ScenarioEvents = [new() { Id = "after.move", Condition = new() { Type = "unit_at", Unit = mover.Id, Cells = [destination] },
                    Effects = [new() { Type = "unit_spawn", Faction = "winner", Unit = "late.flanker", Cells = [opposite],
                        UnitTemplate = new(mover.Combatant, mover.Support) }] }] };
            var moved = WorldActions.Move(state, state.Revision, mover.Id, destination).State;
            Check(moved.Units.Single(u => u.Id == target.Id).Morale.Effective == -1, "move-end reinforcement immediately flanks target");
        }
        foreach (string variant in new[] { "leadership", "temporary", "shortage", "allied", "air", "construction", "new-unit-flanked" })
        {
            int center = 24, destination = map.Neighbor(center, 0), opposite = map.Neighbor(center, 3);
            var target = basis.Units[0] with { Cell = center };
            if (variant == "leadership") target = target with { Combatant = target.Combatant with { Skills = [Ew4Combat.Skill(3)] } };
            if (variant == "temporary") target = target with { Morale = new(1, 3, 1), Combatant = target.Combatant with { Morale = 1 } };
            var template = basis.Units[1].Combatant;
            if (variant == "air") template = template with { Profile = template.Profile with { Id = "fixture.air" } };
            var side = basis.Units[1] with { Cell = opposite };
            var state = basis with { Width = 7, Height = 7,
                Cells = Enumerable.Range(0, 49).Select(i => new CellState { Owner = i == center ? "loser" : "winner" }).ToArray(),
                Units = variant == "new-unit-flanked" ? [target, side, target with { Id = "other.enemy", Cell = map.Neighbor(destination, 0) }] : [target, side],
                UnitLayers = variant == "air" ? new() { Enabled = true, Profiles = new Dictionary<string, UnitLayerProfile> { ["fixture.air"] = new() { Layer = "air" } } } : null,
                Factions = basis.Factions.Select(f => f.Id == "winner" ? f with { Recruitment = new Dictionary<string, RecruitmentGrant> { ["rifle"] = new() } }
                    : variant == "shortage" ? f with { Shortage = 2 } : f).ToArray() };
            if (variant == "allied") state = WorldDiplomacy.Set(state, "winner", "loser", "allied");
            var recruited = WorldActions.Recruit(state, state.Revision, destination, "new.unit", new()
            { Id = "rifle", Template = template, Building = BuildingRequirement.Any, ConstructionTurns = variant == "construction" ? 2 : 0 }).State;
            int expected = variant is "air" or "allied" or "leadership" ? 0 : variant == "temporary" ? 1 : variant == "shortage" ? -2 : -1;
            Check(recruited.Units.Single(u => u.Id == target.Id).Morale.Effective == expected, variant + " uses existing morale rules");
            if (variant == "new-unit-flanked") Check(recruited.Units.Single(u => u.Id == "new.unit").Morale.Effective == -1, "new unit also immediately receives local penalty");
        }
        RunClient(root, output, Check);
        if (mod != null) RunMod(root, output, mod, Check);
        return new(checks, errors);
    }

    private static void RunClient(string root, string output, Action<bool, string> check)
    {
        byte[] Read(string path) => File.ReadAllBytes(Path.Combine(root, "rewrite/data", path.StartsWith("data/") ? "legacy/" + path[5..] : path));
        var content = new ClientContent(Read, Directory.GetFiles(Path.Combine(root, "rewrite/data/original"), "*.btl"));
        var start = content.Start("conquest1", "fra"); var world = start.Session.World; var map = new HexMap(world.Width, world.Height);
        string player = start.Session.PlayerFaction;
        var source = world.Units.First(u => u.Owner == player && u.CommanderId == null && u.Combatant.Profile.Category == "infantry");
        var target = world.Units.First(u => u.Owner != player && u.CommanderId == null && u.Combatant.Profile.Category == "infantry"
            && !WorldDiplomacy.Allied(world, u.Owner, player));
        int destination = world.Cells.Select((cell, index) => (cell, index)).First(p => p.cell.Owner == player && p.cell.BuildingKind == "city"
            && map.Neighbor(p.index, 3) >= 0 && map.Neighbor(map.Neighbor(p.index, 3), 3) >= 0).index;
        int center = map.Neighbor(destination, 3), opposite = map.Neighbor(center, 3);
        var offer = start.Rules.Recruitment[player].Values.First(o => o.Template?.Profile.Category == "infantry"
            && world.Factions.Single(f => f.Id == player).Recruitment.ContainsKey(o.Id));
        var fixture = world with { Phase = TurnPhase.Active, PendingDialogue = null, QueuedDialogues = [],
            Units = [target with { Cell = center }, source with { Cell = opposite }],
            Cells = world.Cells.Select((c, i) => i == center || i == destination || i == opposite ? c with
            {
                Owner = i == center ? target.Owner : player, Terrain = new(), BuildingKind = i == destination ? "city" : null,
                BuildingLevel = i == destination ? 3 : 0, BuildingConstructionTurns = 0
            } : c).ToArray(),
            Factions = world.Factions.Select(f => f.Id == player ? f with { Resources = new(100000, 100000, 100000), TurnUses = new Dictionary<string, int>() } : f).ToArray() };
        string profile = Path.Combine(output, "profile"); Directory.CreateDirectory(Path.Combine(profile, "saves/mode-2"));
        File.WriteAllBytes(Path.Combine(profile, "saves/mode-2/slot-1.json"), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            new ClientSlot("conquest1", "fra", SessionSave.Encode(start.Session with { World = fixture })), ClientGame.Json));
        var host = new ClientGame(content, profile);
        System.Text.Json.JsonElement Call(string route, object command)
        {
            using var result = System.Text.Json.JsonDocument.Parse(host.Dispatch("/api/" + route, System.Text.Json.JsonSerializer.Serialize(command, ClientGame.Json)));
            if (!result.RootElement.GetProperty("ok").GetBoolean()) throw new InvalidOperationException(result.RootElement.ToString());
            check(true, "client " + route);return result.RootElement.GetProperty("data").Clone();
        }
        var loaded = Call("load", new { mode = 2, slot = 1 });
        var recruited = Call("action", new { op = "recruit", cell = destination, offer = offer.Id, revision = loaded.GetProperty("revision").GetInt64(), delta = true });
        var units = recruited.TryGetProperty("unitUpdates", out var updates) ? updates : recruited.GetProperty("units");
        check(units.EnumerateArray().Single(u => u.GetProperty("id").GetString() == target.Id).GetProperty("morale").GetInt32() == -1,
            "actual client recruitment delta includes immediate morale drop");
        File.WriteAllText(Path.Combine(output, "client-fixture.json"), System.Text.Json.JsonSerializer.Serialize(new
        { slot = 1, mode = 2, target = target.Id, cell = destination, offer = offer.Id }, ClientGame.Json));
    }

    private static void RunMod(string root, string output, string package, Action<bool, string> check)
    {
        using var zip = ZipFile.OpenRead(package);
        byte[] Read(string path)
        {
            string relative = path.StartsWith("data/") ? "legacy/" + path[5..] : path;
            var entry = zip.GetEntry(relative);if (entry == null) return File.ReadAllBytes(Path.Combine(root, "rewrite/data", relative));
            using var source = entry.Open();using var data = new MemoryStream();source.CopyTo(data);return data.ToArray();
        }
        var battles = Directory.GetFiles(Path.Combine(root, "rewrite/data/original"), "*.btl").Select(Path.GetFileName)
            .Concat(zip.Entries.Where(e => e.FullName.StartsWith("original/") && e.FullName.EndsWith(".btl")).Select(e => Path.GetFileName(e.FullName)))
            .Select(n => n!).Distinct(StringComparer.Ordinal);
        var content = new ClientContent(Read, battles);
        string country = content.Battle("conquest7").Factions.First(f => f.CountryId.Contains("yn")).CountryId;
        var start = content.Start("conquest7", country);var world = start.Session.World;string player = start.Session.PlayerFaction;
        for (int budget = 0; StoryPlayback.Current(world) is { } run && budget < 256; budget++)
        {
            var step = StoryPlayback.Step(world.Story!, run);
            var decision = StoryPlayback.DecisionWorld(world, run, content.Extensions.Bus.Scripts);
            string? choice = step.Choices.FirstOrDefault(c => c.Condition == null
                || ScenarioRules.Match(decision, c.Condition, content.Extensions.Bus.Scripts))?.Id;
            world = StoryPlayback.Advance(world, run.Id, step.Id, choice, false, content.Extensions.Bus.Scripts).State;
        }
        if (world.PendingDialogue == null && world.Phase is not (TurnPhase.Active or TurnPhase.Finished))
            world = WorldTurns.Resume(world, world.Revision, start.Rules.Turns).State;
        check(StoryPlayback.Current(world) == null && world.Phase == TurnPhase.Active, "full Mod opening genuinely completed");
        var map = new HexMap(world.Width, world.Height);
        var actor = world.Units.First(u => u.Owner == player && !WorldUnitLayers.Air(world, u) && u.Combatant.Profile.Category == "infantry");
        var target = world.Units.First(u => u.Owner != player && !WorldUnitLayers.Air(world, u) && u.Combatant.Profile.Category == "infantry"
            && u.CommanderId == null && !u.Combatant.Has(Ew4Combat.Skill(3)) && WorldDiplomacy.Hostile(world, u.Owner, player, world.DiplomacyNeutralCamps));
        var site = world.Cells.Select((cell, index) => (cell, index)).Where(p => p.cell.Owner == player && p.cell.BuildingKind == "city")
            .SelectMany(p => Enumerable.Range(0, 6).Select(direction => (Cell: p.index, Center: map.Neighbor(p.index, direction), Direction: direction)))
            .First(p => p.Center >= 0 && map.Neighbor(p.Center, p.Direction) >= 0
                && new[] { p.Cell, p.Center, map.Neighbor(p.Center, p.Direction) }.All(c => world.Cells[c].Terrain.CanTraverse() && !world.Cells[c].Terrain.Sea
                    && !world.Units.Any(u => u.Id != actor.Id && u.Id != target.Id && u.Cell == c)));
        int opposite = map.Neighbor(site.Center, site.Direction);
        var fixture = world with {
            Units = world.Units.Select(u => u.Id == actor.Id ? u with { Cell = opposite } : u.Id == target.Id ? u with
                { Cell = site.Center, Morale = new(), LocalPenalty = 0, Combatant = u.Combatant with { Morale = 0 } } : u).ToArray(),
            Factions = world.Factions.Select(f => f.Id == player ? f with { Resources = new(100000, 100000, 100000), TurnUses = new Dictionary<string, int>() } : f).ToArray() };
        var offer = start.Rules.Recruitment[player].Values.First(o => o.Template?.Profile.Category == "infantry" && WorldActions.CanRecruit(fixture, site.Cell, o));
        var recruited = WorldActions.Recruit(fixture, fixture.Revision, site.Cell, "morale.full-mod.recruit", offer, start.Rules.Movement.Extensions).State;
        var actual = recruited.Units.Single(u => u.Id == target.Id);
        check(actual.LocalPenalty == WorldTurns.LocalPenalty(recruited, map, site.Center, target.Owner, world.DiplomacyNeutralCamps)
            && actual.LocalPenalty >= 1, "full Mod original profiles immediately update local flank");
        check(actual.Morale.Effective == actual.Combatant.Morale && actual.Morale.Effective < 0, "full Mod target immediately shows reduced morale");
        check(recruited.Units.Count == world.Units.Count + 1 && recruited.ScenarioEvents.Count == world.ScenarioEvents.Count
            && recruited.Cells.Count == world.Cells.Count, "full Mod armies, events and map remain present");
        check(recruited.RandomState == world.RandomState && recruited.AiRandomState == world.AiRandomState, "full Mod recruitment preserves both random streams");
        File.WriteAllText(Path.Combine(output, "full-mod.json"), System.Text.Json.JsonSerializer.Serialize(new
        { package, scenario = "conquest7", country, cells = recruited.Cells.Count, units = recruited.Units.Count, events = recruited.ScenarioEvents.Count,
            target = target.Id, actual.LocalPenalty, morale = actual.Morale.Effective, errors = 0 }, ClientGame.Json));
    }
}
