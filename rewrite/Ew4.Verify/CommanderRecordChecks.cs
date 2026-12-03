using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Persistence;

internal static class CommanderRecordChecks
{
    public static int Run(string root, string profile)
    {
        int checks = 0;
        void Check(bool passed, string label)
        {
            checks++;
            if (!passed) throw new InvalidOperationException("Commander records: " + label);
        }

        byte[] Read(string path) => File.ReadAllBytes(Path.Combine(root, "rewrite/data", path.StartsWith("data/") ? "legacy/" + path[5..] : path));
        var content = new ClientContent(Read, Directory.EnumerateFiles(Path.Combine(root, "rewrite/data/original"), "*.btl"));
        var start = content.Start("conquest1", "fra");
        var session = start.Session with { BattleId = "record-conquest" };
        var world = session.World with { ActiveFaction = session.PlayerFaction, PendingDialogue = null, QueuedDialogues = [], Phase = TurnPhase.Active };
        var map = new HexMap(world.Width, world.Height);
        var occupied = world.Units.Select(unit => unit.Cell).ToHashSet();
        var attack = (from source in world.Units
                      where source.CommanderId != null && source.Owner == session.PlayerFaction
                      from target in world.Units
                      where !WorldDiplomacy.Allied(world, source.Owner, target.Owner)
                          && WorldUnitLayers.CanAttack(world, source, target)
                      from cell in map.Within(source.Cell, source.Combatant.Profile.MaximumRange)
                      where !occupied.Contains(cell) && map.Distance(source.Cell, cell) >= source.Combatant.Profile.MinimumRange
                          && WorldUnitLayers.ValidTerrain(world, target.Combatant.Profile, cell)
                      select (source, target, cell)).First();
        string instance = attack.source.CommanderId!;
        string definition = "ew4.commander." + content.Catalogs.Runtime.Commanders.Keys.First();
        var definitions = new Dictionary<string, string> { [instance] = definition };
        var wounded = world with { Units = world.Units.Select(unit => unit.Id == attack.target.Id
            ? unit with { Cell = attack.cell, Combatant = unit.Combatant with { Health = 1 } } : unit).ToArray() };
        var preview = WorldBattle.Preview(wounded, wounded.Revision, attack.source.Id, attack.target.Id, start.Rules.Battle);
        Check(wounded.CommanderBattleRecords.Count == 0 && preview.Main.DefenderDamage > 0, "preview leaves records untouched");
        var hit = WorldBattle.Attack(wounded, wounded.Revision, attack.source.Id, attack.target.Id, start.Rules.Battle);
        var tracked = hit.State.CommanderBattleRecords[instance];
        Check(tracked.DefeatedTroops >= 1 && tracked.MaximumDamage >= preview.Main.DefenderDamage
            && hit.State.Units.All(unit => unit.Id != attack.target.Id), "real combat records credited kill and damage");
        Check(hit.State.CommanderBattleRecords.Keys.All(key => hit.State.Commanders.Single(commander => commander.Id == key).Owner == session.PlayerFaction), "enemy counters excluded");
        var binding = new SessionContentBinding(session.ContentRevision, world.ContentRevision, session.Account.ContentRevision);
        var resumed = SessionSave.Decode(SessionSave.Encode(session with { World = hit.State }), binding);
        Check(resumed.World.CommanderBattleRecords[instance] == tracked, "midbattle stats survive save/load");
        Check(SessionSave.Decode(SessionSave.Encode(session), binding).World.CommanderBattleRecords.Count == 0, "omitted stats load as empty");
        var final = resumed with { World = resumed.World with { Phase = TurnPhase.Finished, Outcome = BattleOutcome.Victory, PendingDialogue = null } };
        var won = BattleSettlement.Settle(final, 2, "conquest1", 1, 0, "fra", scenarioDefinitions: definitions);
        var recorded = won.Account.CommanderRecords[definition];
        Check(recorded == new CommanderRecord(tracked.DefeatedTroops, tracked.MaximumDamage, 0, 1), "conquest settles all four fields");
        Check(BattleSettlement.Settle(won, 2, "conquest1", 1, 0, "fra", scenarioDefinitions: definitions).Account.CommanderRecords[definition] == recorded,
            "same receipt does not double count");

        var stage = final with { BattleId = "record-stage", Account = won.Account };
        var cleared = BattleSettlement.Settle(stage, 1, "test.stage", 1, 0, scenarioDefinitions: definitions);
        Check(cleared.Account.CommanderRecords[definition] == recorded with { DefeatedTroops = tracked.DefeatedTroops * 2, StagesCleared = 1 },
            "new wins increment the appropriate clear count and retain the maximum");
        var defeat = stage with { BattleId = "record-defeat", Account = cleared.Account, World = stage.World with { Outcome = BattleOutcome.Defeat,
            Units = stage.World.Units.Where(unit => unit.CommanderId != instance).ToArray(),
            Commanders = stage.World.Commanders.Select(commander => commander.Id == instance ? commander with { Withdrawn = true } : commander).ToArray() } };
        var lost = BattleSettlement.Settle(defeat, 1, "test.stage", 1, 0, scenarioDefinitions: definitions);
        Check(lost.Account.CommanderRecords[definition] == recorded with { DefeatedTroops = tracked.DefeatedTroops * 3, StagesCleared = 1 },
            "defeat preserves withdrawn commanders' stats without a clear");
        Check(SessionSave.Decode(SessionSave.Encode(cleared), binding).Account.CommanderRecords[definition] == cleared.Account.CommanderRecords[definition],
            "career stats survive session save/load");

        Directory.CreateDirectory(profile);
        var account = cleared.Account with { Roster = [content.Catalogs.Accounts.FromDefinition(content.Catalogs.Runtime.Commanders.Keys.Skip(1).First(), "record.owned")] };
        File.WriteAllBytes(Path.Combine(profile, "account.json"), JsonSerializer.SerializeToUtf8Bytes(account, ClientGame.Json));
        using var response = JsonDocument.Parse(new ClientGame(content, profile).Dispatch("/api/commander-records", "{}"));
        var entries = response.RootElement.GetProperty("data").GetProperty("entries").EnumerateArray().ToArray();
        Check(entries.Length >= 2 && entries.Any(entry => entry.GetProperty("id").GetString() == definition
            && entry.GetProperty("stats").GetProperty("conquestsCleared").GetInt64() == 1
            && entry.GetProperty("image").GetString()?.EndsWith(".png") == true), "API returns localized catalog entries and stats");
        Check(entries.Any(entry => entry.GetProperty("id").GetString() == account.Roster[0].DefinitionId
            && entry.GetProperty("stats").GetProperty("defeatedTroops").GetInt64() == 0), "owned commander with zero stats is visible");

        var aliases = content.Catalogs.Runtime.SourceTrees.GetProperty("def_commander.xml").GetProperty("children")
            .EnumerateArray().Select(entry => entry.GetProperty("attributes"))
            .Select(attributes => new { Id = "ew4.commander." + attributes.GetProperty("id").GetString(),
                Name = content.Label(attributes.GetProperty("name").GetString()!) })
            .GroupBy(entry => entry.Name, StringComparer.Ordinal).Single(group => group.Key == content.Label("MacDonald") && group.Count() > 1).ToArray();
        var aliasAccount = account with { Roster = [], CommanderRecords = new Dictionary<string, CommanderRecord>
        {
            [aliases[0].Id] = new(3, 90, 2, 1), [aliases[1].Id] = new(7, 60, 4, 3)
        } };
        var accountPath = Path.Combine(profile, "account.json");
        File.WriteAllBytes(accountPath, JsonSerializer.SerializeToUtf8Bytes(aliasAccount, ClientGame.Json));
        var originalBytes = File.ReadAllBytes(accountPath);
        var game = new ClientGame(content, profile);
        using var merged = JsonDocument.Parse(game.Dispatch("/api/commander-records", "{}"));
        var mergedEntries = merged.RootElement.GetProperty("data").GetProperty("entries").EnumerateArray().ToArray();
        Check(mergedEntries.Length == 1 && mergedEntries[0].GetProperty("name").GetString() == aliases[0].Name,
            "same localized name across definition IDs produces one card, including unowned history");
        Check(mergedEntries[0].GetProperty("stats").Deserialize<CommanderRecord>(ClientGame.Json) == new CommanderRecord(10, 90, 6, 4),
            "career counters sum while damage takes the maximum");
        Check(File.ReadAllBytes(accountPath).SequenceEqual(originalBytes), "viewing merged records preserves original account bytes");
        Check(game.Dispatch("/api/commander-records", "{}") == merged.RootElement.GetRawText(), "reopening records does not accumulate totals");
        var ownedAlias = content.Catalogs.Accounts.FromDefinition(int.Parse(aliases[1].Id["ew4.commander.".Length..]), "record.alias") with { Items = [] };
        File.WriteAllBytes(accountPath, JsonSerializer.SerializeToUtf8Bytes(aliasAccount with { Roster = [ownedAlias],
            CommanderRecords = new Dictionary<string, CommanderRecord> { [aliases[0].Id] = new(5, 80, 1, 2) } }, ClientGame.Json));
        using var ownedMerged = JsonDocument.Parse(new ClientGame(content, profile).Dispatch("/api/commander-records", "{}"));
        Check(ownedMerged.RootElement.GetProperty("ok").GetBoolean(), "owned alias account loads: " + ownedMerged.RootElement.GetRawText());
        var ownedEntry = ownedMerged.RootElement.GetProperty("data").GetProperty("entries").EnumerateArray().Single();
        Check(ownedEntry.GetProperty("id").GetString() == aliases[1].Id
            && ownedEntry.GetProperty("stats").GetProperty("defeatedTroops").GetInt64() == 5,
            "owned zero-stat alias shares historical stats and supplies the card portrait");
        return checks;
    }
}
