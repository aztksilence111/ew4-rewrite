using System.Text.Json;
using Ew4.Core;
using Ew4.Mods;
using Ew4.Persistence;

internal static class NativeSkillCompositionModChecks
{
    internal static int Run(string root, string output)
    {
        int count = 0;
        void Check(bool ok, string label) { count++; if (!ok) throw new Exception("Native composition Mod: " + label); }
        string data = Path.Combine(root, "rewrite/data"), example = Path.Combine(root, "rewrite/mod-kit/examples/native-skill-composition");
        var baseline = new ModBase(p => File.ReadAllBytes(Path.Combine(data, p)),
            Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(data, p).Replace('\\', '/')));
        string author = Path.Combine(output, "author");
        foreach (string file in Directory.EnumerateFiles(Path.Combine(example, "rewrite"), "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(author, Path.GetRelativePath(example, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(file, target, false);
        }
        var store = new ModStore(baseline, Path.Combine(output, "installed"), Path.Combine(output, "profiles"));
        store.Seal(author, "native-composition-example", "原版效果组合", "1.0", ["conquest1"]);
        var imported = store.Import(author, "ignored", "ignored"); store.Activate(imported.Key);
        var content = baseline.Content(store.Read, ["conquest1"]);
        var commander = content.Catalogs.Runtime.Commanders[1].Definition;
        Check(commander.HasSkill(4) && commander.HasSkill(33), "import reaches runtime definitions");
        Check(NativeSkillComposition.Value(commander, 4, "multiplier", 1.5) == 2.25, "numeric override preserved");
        Check(NativeSkillComposition.Value(commander, 33, "maximum", 5) == 8, "teaching cap preserved");
        var initial = content.Start("conquest1", "fra");
        Check(SessionSave.Decode(SessionSave.Encode(initial.Session), new(initial.Session.ContentRevision,
            initial.Session.World.ContentRevision, initial.Session.Account.ContentRevision)).World.ScenarioId == "conquest1", "imported session save round trip");
        using var response = JsonDocument.Parse(store.Dispatch("/api/start", "{\"scenario\":\"conquest1\",\"country\":\"fra\"}"));
        Check(response.RootElement.GetProperty("ok").GetBoolean(), "public API start");
        string archive = Path.Combine(output, "example.ew4mod"); store.Export(imported.Key, archive);
        var second = new ModStore(baseline, Path.Combine(output, "reimported"), Path.Combine(output, "reprofiles"));
        var reimported = second.Import(archive, "ignored", "ignored"); second.Activate(reimported.Key);
        Check(imported.LogicRevision == reimported.LogicRevision, "export/reimport keeps logic identity");
        var reloaded = baseline.Content(second.Read, ["conquest1"]);
        Check(NativeSkillComposition.Value(reloaded.Catalogs.Runtime.Commanders[1].Definition, 4, "multiplier", 1.5) == 2.25, "archive retains composed parameters");
        string skills = Path.Combine(author, "rewrite/definitions/skills.json");
        File.WriteAllText(skills, File.ReadAllText(skills).Replace("2.25", "2.5"));
        store.Seal(author, imported.Id, "原版效果组合", "1.1", ["conquest1"]);
        var edited = store.Import(author, "ignored", "ignored");
        Check(edited.LogicRevision != imported.LogicRevision, "parameter-only author edit isolates rules");
        return count;
    }
}
