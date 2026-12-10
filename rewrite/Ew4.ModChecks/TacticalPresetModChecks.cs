using System.Text.Json;
using Ew4.Core;
using Ew4.Mods;
using Ew4.Persistence;

internal static class TacticalPresetModChecks
{
    internal static object Run(string root, string output, string fullAuthor)
    {
        int count = 0;
        void Check(bool ok, string label) { count++; if (!ok) throw new Exception("Tactical preset Mod: " + label); }
        string data = Path.Combine(root, "rewrite/data");
        var baseline = new ModBase(p => File.ReadAllBytes(Path.Combine(data, p)),
            Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(data, p).Replace('\\', '/')));
        var store = new ModStore(baseline, Path.Combine(output, "installed"), Path.Combine(output, "profiles"));
        string example = Path.Combine(root, "rewrite/mod-kit/examples/tactical-presets"), author = Path.Combine(output, "example");
        foreach (string file in Directory.EnumerateFiles(example, "*.json", SearchOption.AllDirectories))
        {
            string target = Path.Combine(author, Path.GetRelativePath(example, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(file, target, false);
        }
        store.Seal(author, "tactical-presets", "组合技能示例", "1.0", ["conquest1"]);
        var imported = store.Import(author, "ignored", "ignored"); store.Activate(imported.Key);
        var content = baseline.Content(store.Read, ["conquest1"]);
        var slots = content.Catalogs.Runtime.Commanders[1].Definition.SkillSlots;
        Check(slots.Count(s => s.Id.StartsWith("example.")) == 4, "four displayed slots, no hidden child skills");
        Check(content.Extensions.Bus.Skills["example.breakthrough"].Order?.Additional.Length == 1, "composition reaches imported rule engine");
        var initial = content.Start("conquest1", "fra", null, null, null, 100, 200).Session;
        var restored = SessionSave.Decode(SessionSave.Encode(initial), new(initial.ContentRevision, initial.World.ContentRevision, initial.Account.ContentRevision));
        Check(WorldSave.Encode(restored.World).SequenceEqual(WorldSave.Encode(initial.World)), "imported start and session save preserve both RNGs");
        using var response = JsonDocument.Parse(store.Dispatch("/api/start", "{\"scenario\":\"conquest1\",\"country\":\"fra\"}"));
        Check(response.RootElement.GetProperty("ok").GetBoolean(), "public API imported start");
        string archive = Path.Combine(output, "example.ew4mod"); store.Export(imported.Key, archive);
        var second = new ModStore(baseline, Path.Combine(output, "second"), Path.Combine(output, "second-profiles"));
        var reimported = second.Import(archive, "ignored", "ignored"); second.Activate(reimported.Key);
        Check(imported.LogicRevision == reimported.LogicRevision, "archive reimport retains preset logic identity");
        var embedded = baseline.Content(p => {
            string file = Path.Combine(author, p); return File.Exists(file) ? File.ReadAllBytes(file) : File.ReadAllBytes(Path.Combine(data, p));
        }, ["conquest1"]);
        Check(embedded.Extensions.Revision == content.Extensions.Revision, "same author content produces identical imported and embedded extensions");
        var direct = embedded.Start("conquest1", "fra", null, null, null, 100, 200).Session;
        Check(WorldSave.Encode(direct.World).SequenceEqual(WorldSave.Encode(initial.World)), "same opening world, imported versus embedded");
        string definitions = Path.Combine(author, "rewrite/definitions/tactical-presets.json");
        File.WriteAllText(definitions, File.ReadAllText(definitions).Replace("\"perTurn\": 1", "\"perTurn\": 2"));
        store.Seal(author, "tactical-presets", "组合技能示例", "1.1", ["conquest1"]);
        Check(store.Import(author, "ignored", "ignored").LogicRevision != imported.LogicRevision, "parameter edit invalidates content identity");

        string[] scenarios = ["conquest7", "conquest8", "campaign7_01", "campaign7_02", "campaign7_03", "campaign7_04", "campaign7_05",
            "campaign7_06", "campaign7_07", "campaign7_08", "campaign7_09", "campaign7_10", "campaign7_11"];
        var full = baseline.Content(p => {
            string file = Path.Combine(fullAuthor, p); return File.Exists(file) ? File.ReadAllBytes(file) : File.ReadAllBytes(Path.Combine(data, p));
        }, scenarios);
        var changed = full.Extensions.Bus.Skills.Values.Where(s => s.Presets.Count > 0).ToArray();
        Check(changed.Length == 26 && changed.Sum(s => s.Presets.Count) == 32, "full Mod contains all 26 changes and 32 preset components");
        foreach (var skill in changed)
        {
            Check(skill.Kind == "passive" && skill.Order != null, "full Mod compiles " + skill.Id);
            Check(full.Catalogs.Runtime.Commanders.Values.Any(c => c.Definition.SkillSlots.Any(s => s.Id == skill.Id)), "real commander binding " + skill.Id);
        }
        store.Seal(fullAuthor, "tuiyuan-ejiu-republic-campaigns", "欧陆战争4：颓垣饿鸠", "0.1.43-role.1", scenarios);
        var candidate = store.Import(fullAuthor, "ignored", "ignored"); store.Activate(candidate.Key);
        var importedFull = baseline.Content(store.Read, scenarios);
        Check(importedFull.Extensions.Revision == full.Extensions.Revision, "full Mod imported and embedded same compiled extensions");
        foreach (string scenario in new[] { "conquest7", "campaign7_01", "campaign7_10" })
        {
            string? country = scenario.StartsWith("conquest") ? importedFull.Battle(scenario).Factions.First().CountryId : null;
            var session = importedFull.Start(scenario, country, null, null, null, 100, 200).Session;
            var sameOpening = full.Start(scenario, country, null, null, null, 100, 200).Session;
            Check(WorldSave.Encode(session.World).SequenceEqual(WorldSave.Encode(sameOpening.World)), "full Mod same imported/embedded opening " + scenario);
            var roundTrip = SessionSave.Decode(SessionSave.Encode(session), new(session.ContentRevision, session.World.ContentRevision, session.Account.ContentRevision));
            Check(WorldSave.Encode(session.World).SequenceEqual(WorldSave.Encode(roundTrip.World)), "full Mod start/save " + scenario);
        }
        string fullArchive = Path.Combine(output, "role-candidate.ew4mod"); store.Export(candidate.Key, fullArchive);
        var importedAgain = second.Import(fullArchive, "ignored", "ignored");
        Check(importedAgain.LogicRevision == candidate.LogicRevision, "full Mod export/reimport");
        return new { checks = count, changedSkills = changed.Length, presetComponents = changed.Sum(s => s.Presets.Count),
            resources = candidate.Files, logicRevision = candidate.LogicRevision, key = candidate.Key, errors = 0 };
    }
}
