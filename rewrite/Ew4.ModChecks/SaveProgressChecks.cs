using System.Text;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Ew4.Client;
using Ew4.Core;
using Ew4.Mods;
using Ew4.Persistence;

internal static class SaveProgressChecks
{
    internal static object Run(string root, string output)
    {
        Directory.CreateDirectory(output);
        int checks = 0;
        void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
        string data = Path.Combine(root, "rewrite/data");
        byte[] Read(string name) => File.ReadAllBytes(name.StartsWith("frontend/", StringComparison.Ordinal)
            ? Path.Combine(root, "rewrite/Ew4.Web/wwwroot", name[9..]) : Path.Combine(data, name));
        var baseline = new ModBase(Read, Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(data, p).Replace('\\', '/')));
        var content = baseline.Content(Read, baseline.Scenarios);
        var initial = content.Start("conquest1", "fra");
        var sourceUnit = initial.Session.World.Units.First(u => u.CommanderId == null && u.Combatant.Profile.Category == "infantry"
            && content.Catalogs.Runtime.Profiles.ContainsKey(u.Combatant.Profile.Id));
        var army = XDocument.Parse(Encoding.UTF8.GetString(Read("original/def_army.xml")));
        var declaration = army.Descendants("army").Single(a => "ew4.unit." + a.Parent!.Attribute("name")!.Value + "."
            + LegacyCatalogConverter.Slug(a.Attribute("name")!.Value) + "." + a.Attribute("grade")!.Value == sourceUnit.Combatant.Profile.Id);
        int oldHealth = (int)declaration.Attribute("strength")!;
        declaration.SetAttributeValue("strength", oldHealth + 9);
        var commandersXml = XDocument.Parse(Encoding.UTF8.GetString(Read("original/def_commander.xml")));
        var napoleon = commandersXml.Root!.Elements().Single(e => (string?)e.Attribute("id") == "1");
        int oldStars = (int)napoleon.Attribute("infantry")!;
        napoleon.SetAttributeValue("infantry", oldStars + 2);
        var overlay = new Dictionary<string, byte[]> {
            ["original/def_army.xml"] = Encoding.UTF8.GetBytes(army.ToString()),
            ["original/def_commander.xml"] = Encoding.UTF8.GetBytes(commandersXml.ToString()) };
        byte[] EditedRead(string name) => overlay.GetValueOrDefault(name) ?? Read(name);
        var prepared = StartupAssets.PreparePackage(EditedRead, () => baseline.Files, "locally-edited-apk", Path.Combine(output, "startup"));
        Check(prepared.Content.SaveNamespace != null, "edited APK has distinct content fingerprint");
        var editedContent = prepared.Content.Content(prepared.Content.Read, prepared.Content.Scenarios);
        Check(editedContent.Catalogs.Runtime.Profiles[sourceUnit.Combatant.Profile.Id].Profile.MaxHealth == oldHealth + 9, "edited APK raw template applied");
        var owned = content.Catalogs.Accounts.FromDefinition(1, "owned.napoleon");
        var learned = owned.Learning.Abilities.ToDictionary(p => p.Key, p => p.Value); learned["infantry"] += 1;
        owned = owned with { Learning = owned.Learning with { Abilities = learned } };
        string campaign = content.Scenarios.First(s => s.Mode == 1).Id;
        var definition = content.Catalogs.Accounts.Rules().Definitions[owned.DefinitionId];
        var account = initial.Session.Account with { Medals = 1234567, Roster = [owned], UnlockedCampaigns = [campaign],
            CampaignStars = new Dictionary<string, int> { [campaign] = 3 },
            CommanderBases = new Dictionary<string, CommanderAbilityBase> { [owned.DefinitionId] = new(definition.Movement, definition.Stars) } };
        var world = initial.Session.World with { Units = initial.Session.World.Units.Select(u => u.Id == sourceUnit.Id ? u with {
            Combatant = u.Combatant with { Health = u.Combatant.MaximumHealth - 7 }, RemainingMovement = 0 } : u).ToArray() };
        var session = initial.Session with { World = world, Account = account };
        session.Validate();
        var rules = world.Units.Select(u => u.Combatant.Profile.Id).Distinct().Where(content.Catalogs.Runtime.Profiles.ContainsKey)
            .ToDictionary(id => id, id => content.Catalogs.Runtime.Profiles[id].Profile);
        var slot = new ClientSlot("conquest1", "fra", SessionSave.Encode(session), Round: world.Round, ModName: "原版", SaveIdentity: "builtin", RuleProfiles: rules);
        string sourceSaves = Path.Combine(output, "source"); Directory.CreateDirectory(Path.Combine(sourceSaves, "saves/mode-2"));
        File.WriteAllBytes(Path.Combine(sourceSaves, "account.json"), JsonSerializer.SerializeToUtf8Bytes(account, ClientGame.Json));
        File.WriteAllBytes(Path.Combine(sourceSaves, "saves/mode-2/slot-1.json"), JsonSerializer.SerializeToUtf8Bytes(slot, ClientGame.Json));
        var sourceStore = new ModStore(baseline, Path.Combine(output, "source-mods"), sourceSaves);
        using var export = new MemoryStream(); sourceStore.ExportSaves(export, "progress-check");
        byte[] archive = export.ToArray();
        File.WriteAllBytes(Path.Combine(output, "export.zip"), archive);
        string targetSaves = Path.Combine(output, "edited");
        var edited = new ModStore(prepared.Content, Path.Combine(output, "edited-mods"), targetSaves);
        var preview = edited.ImportSaves(new MemoryStream(archive), mode: "current", sourceIdentity: "builtin", preview: true);
        Check(preview.Preview && !preview.Imported && preview.Problem == null && !Directory.Exists(targetSaves), "migration preview never writes progress");
        var result = edited.ImportSaves(new MemoryStream(archive), mode: "current", sourceIdentity: "builtin");
        Check(result.Imported && result.TargetIdentity == "builtin", "original progress migrates to edited APK current namespace");
        byte[] Bundle(Dictionary<string, byte[]> entries)
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            {
                foreach (var (name, bytes) in entries) { using var file = zip.CreateEntry("saves/" + name).Open(); file.Write(bytes); }
                using var info = zip.CreateEntry("export-info.json").Open();
                JsonSerializer.Serialize(info, new { format = "ew4-save-export", version = 1, files = entries.Select(p => new {
                    path = "saves/" + p.Key, bytes = p.Value.Length, sha256 = Convert.ToHexStringLower(SHA256.HashData(p.Value)) }) });
            }
            return stream.ToArray();
        }
        var incoming = new Dictionary<string, byte[]> { ["account.json"] = JsonSerializer.SerializeToUtf8Bytes(account, ClientGame.Json),
            ["session.json"] = JsonSerializer.SerializeToUtf8Bytes(slot with { Scenario = "nonexistent-scenario" }, ClientGame.Json) };
        File.WriteAllBytes(Path.Combine(output, "incompatible-export.zip"), Bundle(incoming));
        string incompatibleRoot = Path.Combine(output, "incompatible");
        var incompatible = new ModStore(prepared.Content, Path.Combine(output, "incompatible-mods"), incompatibleRoot);
        var badPreview = incompatible.ImportSaves(new MemoryStream(Bundle(incoming)), mode: "current", sourceIdentity: "builtin", preview: true);
        Check(badPreview.Problem != null && !Directory.Exists(incompatibleRoot), "incompatible battle is reported before writing even a valid account");
        bool badCommitRejected = false;
        try { incompatible.ImportSaves(new MemoryStream(Bundle(incoming)), mode: "current", sourceIdentity: "builtin"); }
        catch (RuleViolation) { badCommitRejected = true; }
        Check(badCommitRejected && !Directory.Exists(incompatibleRoot), "incompatible commit is atomic and leaves destination empty");
        Check(incompatible.ImportSaves(new MemoryStream(Bundle(incoming)), mode: "current", sourceIdentity: "builtin", accountOnly: true).Imported
            && !File.Exists(Path.Combine(incompatibleRoot, "session.json")), "account-only migration can recover progress when battles are incompatible");
        incoming["session.json"] = JsonSerializer.SerializeToUtf8Bytes(slot, ClientGame.Json);
        incoming["session.json.bak"] = [0, 255, 1];
        var backupPreview = incompatible.ImportSaves(new MemoryStream(Bundle(incoming)), mode: "current", sourceIdentity: "builtin", preview: true);
        Check(backupPreview.Problem == null && backupPreview.Warnings!.Any(w => w.Contains("session.json.bak")), "damaged optional backup is identified without discarding valid live progress");
        var tampered = JsonNode.Parse(slot.Session)!; tampered["payload"]!["revision"] = session.Revision + 1;
        incoming["session.json"] = JsonSerializer.SerializeToUtf8Bytes(slot with { Session = Encoding.UTF8.GetBytes(tampered.ToJsonString()) }, ClientGame.Json);
        Check(incompatible.ImportSaves(new MemoryStream(Bundle(incoming)), mode: "current", sourceIdentity: "builtin", preview: true).Problem != null,
            "migration verifies inner save checksums even when outer ZIP hashes are correct");
        incoming["session.json"] = JsonSerializer.SerializeToUtf8Bytes(slot with { SaveIdentity = "mods/foreign/progress" }, ClientGame.Json);
        Check(incompatible.ImportSaves(new MemoryStream(Bundle(incoming)), mode: "current", sourceIdentity: "builtin", preview: true).Problem != null,
            "foreign embedded battle identity cannot masquerade as selected source");
        JsonNode Call(ModStore store, string route, object payload)
        {
            var response = JsonNode.Parse(store.Dispatch("/api/" + route, JsonSerializer.Serialize(payload)))!;
            Check((bool?)response["ok"] == true, route + ": " + (string?)response["message"]);
            return response["data"]!;
        }
        Call(edited, "headquarters", new { });
        var importedAccount = JsonSerializer.Deserialize<PlayerAccount>(File.ReadAllBytes(Path.Combine(targetSaves, "account.json")), ClientGame.Json)!;
        Check(importedAccount.Medals == account.Medals && importedAccount.Roster.Single().Id == owned.Id, "medals and recruited commander are visible in target account");
        Check(importedAccount.Roster.Single().Learning.Abilities["infantry"] == learned["infantry"] + 2, "definition delta keeps earned star above new baseline");
        var catalog = Call(edited, "catalog", new { });
        Check(catalog["unlockedCampaigns"]!.AsArray().Any(p => (string?)p == campaign) && (int?)catalog["campaignStars"]![campaign] == 3, "public catalog shows original unlocks and campaign stars");
        var migratedSlot = JsonSerializer.Deserialize<ClientSlot>(File.ReadAllBytes(Path.Combine(targetSaves, "saves/mode-2/slot-1.json")), ClientGame.Json)!;
        GameSession Decode(ClientSlot saved)
        {
            using var document = JsonDocument.Parse(saved.Session); var p = document.RootElement.GetProperty("payload");
            return SessionSave.Decode(saved.Session, new(p.GetProperty("contentRevision").GetString()!, p.GetProperty("world").GetProperty("payload").GetProperty("contentRevision").GetString()!, p.GetProperty("account").GetProperty("contentRevision").GetString()!));
        }
        var migratedSession = Decode(migratedSlot);
        var migratedUnit = migratedSession.World.Units.Single(u => u.Id == sourceUnit.Id);
        Check(migratedUnit.Combatant.MaximumHealth == sourceUnit.Combatant.MaximumHealth + 9 && migratedUnit.Combatant.Health == sourceUnit.Combatant.MaximumHealth + 2, "battle template delta preserves seven points of damage");
        Check(migratedUnit.Cell == sourceUnit.Cell && migratedUnit.RemainingMovement == 0 && migratedSession.World.Round == world.Round, "migration preserves position round and spent movement");
        Check(migratedSession.World.RandomState == world.RandomState && migratedSession.Revision == session.Revision, "migration does not consume simulation RNG or commit turns");
        Call(edited, "load", new { slot = 1, mode = 2 });
        Check(File.ReadAllBytes(Path.Combine(sourceSaves, "saves/mode-2/slot-1.json")).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(slot, ClientGame.Json)), "source save remains byte-identical");
        Check(Directory.EnumerateFiles(Path.Combine(targetSaves, "recovery"), "account.json", SearchOption.AllDirectories).Any(p => File.ReadAllBytes(p).SequenceEqual(File.ReadAllBytes(Path.Combine(sourceSaves, "account.json")))), "incoming original bytes kept in recovery");
        var reopened = new ModStore(prepared.Content, Path.Combine(output, "edited-mods"), targetSaves);
        Call(reopened, "headquarters", new { });
        var twice = JsonSerializer.Deserialize<PlayerAccount>(File.ReadAllBytes(Path.Combine(targetSaves, "account.json")), ClientGame.Json)!;
        Check(twice.Roster.Single().Learning.Abilities["infantry"] == importedAccount.Roster.Single().Learning.Abilities["infantry"], "account definition delta is not applied twice");
        File.WriteAllBytes(Path.Combine(targetSaves, "account.json"), JsonSerializer.SerializeToUtf8Bytes(twice with { Revision = 9000 }, ClientGame.Json));
        reopened.ImportSaves(new MemoryStream(archive), overwrite: true, mode: "current", sourceIdentity: "builtin", accountOnly: true);
        Check(JsonSerializer.Deserialize<PlayerAccount>(File.ReadAllBytes(Path.Combine(targetSaves, "account.json")), ClientGame.Json)!.Revision > 9000,
            "account-only migration remains newer than destination battle accounts");
        Call(reopened, "load", new { slot = 1, mode = 2 });
        Check(JsonSerializer.Deserialize<PlayerAccount>(File.ReadAllBytes(Path.Combine(targetSaves, "account.json")), ClientGame.Json)!.Revision > 9000,
            "loading a retained battle cannot roll back the imported account");
        byte[] beforeConflict = File.ReadAllBytes(Path.Combine(targetSaves, "account.json"));
        var conflict = reopened.ImportSaves(new MemoryStream(archive), mode: "current", sourceIdentity: "builtin");
        Check(!conflict.Imported && conflict.Conflicts > 0 && File.ReadAllBytes(Path.Combine(targetSaves, "account.json")).SequenceEqual(beforeConflict), "conflicting current migration requires explicit overwrite and does not mutate account");
        var retention = Call(sourceStore, "save-manager", new { op = "save", slot = 1 });
        using var retainedExport = new MemoryStream(); sourceStore.ExportSaves(retainedExport, "retention-check");
        var retentionTarget = new ModStore(prepared.Content, Path.Combine(output, "retention-mods"), Path.Combine(output, "retention-saves"));
        Check(retentionTarget.ImportSaves(new MemoryStream(retainedExport.ToArray()), mode: "current", sourceIdentity: "builtin").Imported, "progress and eight-slot backup contents migrate together");
        Check((bool?)Call(retentionTarget, "save-manager", new { })["slots"]![0]!["exists"] == true, "migrated retention appears in current manager");
        // Install two distinct Mods and update one under the same ID.
        var installed = new List<ModInfo>();
        var mods = new ModStore(baseline, Path.Combine(output, "mods"), Path.Combine(output, "mod-saves"));
        foreach (string id in new[] { "alpha", "beta" })
        {
            string author = Path.Combine(output, "author-" + id); Directory.CreateDirectory(author);
            mods.Seal(author, id, id, "1", ["conquest1"]); installed.Add(mods.Import(author, id, id));
        }
        mods.Activate(installed[0].Key);
        var migratedMod = mods.ImportSaves(new MemoryStream(archive), mode: "current", sourceIdentity: "builtin");
        Check(migratedMod.Imported, "explicit copy can seed a separate Mod from original progress");
        Call(mods, "headquarters", new { });
        mods.Activate(installed[1].Key);
        Check(!(bool)Call(mods, "saves", new { mode = 2 })[1]!["exists"]!, "different Mod cannot see alpha battle");
        string update = Path.Combine(output, "author-update/original"); Directory.CreateDirectory(update);
        File.WriteAllBytes(Path.Combine(update, "def_army.xml"), overlay["original/def_army.xml"]);
        File.WriteAllBytes(Path.Combine(update, "def_commander.xml"), overlay["original/def_commander.xml"]);
        foreach (string file in prepared.Content.Files.Where(p => p.StartsWith("legacy/", StringComparison.Ordinal) || p == "client/manifest.json"))
        {
            string path = Path.Combine(Path.GetDirectoryName(update)!, file); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, prepared.Content.Read(file));
        }
        mods.Seal(Path.GetDirectoryName(update)!, "alpha", "alpha updated", "2", ["conquest1"]);
        var updated = mods.Import(Path.GetDirectoryName(update)!, "ignored", "ignored");
        Check(updated.LogicRevision != installed[0].LogicRevision, "Mod update has a new rule fingerprint");
        mods.Activate(updated.Key);
        Check((bool)Call(mods, "saves", new { mode = 2 })[1]!["exists"]!, "same Mod update inherits stable progress directory");
        Call(mods, "load", new { slot = 1, mode = 2 });
        // Older slots without a baseline remain usable, with a precise limitation.
        var legacyClient = new ClientGame(editedContent, Path.Combine(output, "pure"), modName: "local", saveIdentity: "builtin");
        var oldSlot = slot with { RuleProfiles = null };
        var legacy = legacyClient.PrepareProgressMigration(new Dictionary<string, byte[]> { ["session.json"] = JsonSerializer.SerializeToUtf8Bytes(oldSlot, ClientGame.Json) }, "builtin");
        Check(legacy.Warnings.Length > 0 && Decode(JsonSerializer.Deserialize<ClientSlot>(legacy.Files["session.json"], ClientGame.Json)!).World.Units.Single(u => u.Id == sourceUnit.Id).Combatant.MaximumHealth == sourceUnit.Combatant.MaximumHealth, "legacy snapshot retained instead of guessing base values");
        // A physically different map must be rejected before any target write.
        var badSlot = slot with { Scenario = "nonexistent-scenario" };
        bool rejected = false;
        try { legacyClient.PrepareProgressMigration(new Dictionary<string, byte[]> { ["session.json"] = JsonSerializer.SerializeToUtf8Bytes(badSlot, ClientGame.Json) }, "builtin"); }
        catch (RuleViolation) { rejected = true; }
        Check(rejected && !Directory.Exists(Path.Combine(output, "pure")), "missing scenario rejected without progress mutation");
        string legacySaves = Path.Combine(output, "legacy-saves");
        string legacyIdentity = "builtin/" + new string('a', 64);
        Directory.CreateDirectory(Path.Combine(legacySaves, legacyIdentity));
        var legacyAccountBytes = File.ReadAllBytes(Path.Combine(sourceSaves, "account.json"));
        File.WriteAllBytes(Path.Combine(legacySaves, legacyIdentity, "account.json"), legacyAccountBytes);
        var inherited = new ModStore(prepared.Content, Path.Combine(output, "legacy-mods"), legacySaves);
        Call(inherited, "headquarters", new { });
        Check(File.Exists(Path.Combine(legacySaves, "account.json")) && File.ReadAllBytes(Path.Combine(legacySaves, legacyIdentity, "account.json")).SequenceEqual(legacyAccountBytes), "unique compatible old fingerprint profile is copied automatically, original retained");
        string ambiguousSaves = Path.Combine(output, "ambiguous-saves");
        foreach (string identity in new[] { legacyIdentity, "builtin/" + new string('b', 64) })
        {
            Directory.CreateDirectory(Path.Combine(ambiguousSaves, identity));
            File.WriteAllBytes(Path.Combine(ambiguousSaves, identity, "account.json"), legacyAccountBytes);
        }
        var ambiguous = new ModStore(prepared.Content, Path.Combine(output, "ambiguous-mods"), ambiguousSaves);
        ambiguous.PrepareGame();
        Check(!File.Exists(Path.Combine(ambiguousSaves, "account.json")), "multiple old profiles are not silently selected");
        var manager = Call(ambiguous, "save-manager", new { });
        Check(manager["legacy"]!.AsArray().Count == 2 && ((string?)manager["notice"])?.Contains("多个") == true, "manager offers both old progress choices with explanation");
        Call(ambiguous, "save-manager", new { op = "inherit", sourceIdentity = legacyIdentity, accountOnly = true });
        Check(File.Exists(Path.Combine(ambiguousSaves, "account.json")), "explicit selected legacy account can be inherited");
        return new { checks, errors = 0, output };
    }
}
