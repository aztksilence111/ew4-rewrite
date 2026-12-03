using System.Text.Json;
using System.Text.Json.Nodes;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Mods;
using Ew4.Persistence;

internal static class UnitTypeModChecks
{
    internal static int Run(string root, string output)
    {
        int count = 0;
        void Check(bool pass, string label) { count++; if (!pass) throw new InvalidOperationException("Unit type Mod: " + label); }
        string data = Path.Combine(root, "rewrite/data"), example = Path.Combine(root, "rewrite/mod-kit/examples/unit-types");
        var baseline = new ModBase(p => File.ReadAllBytes(Path.Combine(data, p)),
            Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(data, p).Replace('\\', '/')));
        string author = Path.Combine(output, "author");
        foreach (string file in Directory.EnumerateFiles(example, "*", SearchOption.AllDirectories).Where(p => p.EndsWith(".json", StringComparison.Ordinal)))
        {
            string target = Path.Combine(author, Path.GetRelativePath(example, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(file, target, false);
        }
        var vanilla = baseline.Content(baseline.Read, ["conquest1"]);
        string deployed = vanilla.Start("conquest1", "fra").Session.World.Units.First(u => u.Combatant.Profile.Category == "infantry").Combatant.Profile.Id;
        string typeFile = Path.Combine(author, "rewrite/unit-types.json");
        var typeJson = JsonNode.Parse(File.ReadAllBytes(typeFile))!;
        typeJson["profiles"]![deployed] = typeJson["profiles"]!["ew4.unit.fra.light_infantry.0"]!.DeepClone();
        File.WriteAllText(typeFile, typeJson.ToJsonString());
        var store = new ModStore(baseline, Path.Combine(output, "installed"), Path.Combine(output, "profiles"));
        store.Seal(author, "unit-type-example", "Multi-type example", "1.0", ["conquest1"]);
        var imported = store.Import(author, "ignored", "ignored"); store.Activate(imported.Key);
        var content = baseline.Content(store.Read, ["conquest1"]);
        const string id = "ew4.unit.fra.light_infantry.0";
        var profile = content.Catalogs.Runtime.Profiles[id].Profile;
        Check(profile.TypeRules!.PrimaryTypes!.SequenceEqual(new[] { "infantry", "cavalry" }), "real author example retains multiple main types");
        Check(UnitTypes.Has(profile, "demo.motorized") && profile.Category == "infantry", "custom secondary and physical template");
        Check(content.Catalogs.Runtime.Commanders[1].Definition.Stars["demo.motorized"] == 3, "new commander ability survives import");
        string archive = Path.Combine(output, "example.ew4mod"); store.Export(imported.Key, archive);
        var second = new ModStore(baseline, Path.Combine(output, "reimported"), Path.Combine(output, "reprofiles"));
        var roundTrip = second.Import(archive, "ignored", "ignored"); second.Activate(roundTrip.Key);
        Check(roundTrip.LogicRevision == imported.LogicRevision, "export/import keeps logic fingerprint");
        var reloaded = baseline.Content(second.Read, ["conquest1"]);
        Check(JsonSerializer.Serialize(reloaded.Catalogs.Runtime.Profiles[id].Profile.TypeRules, ExtensionLoader.Json)
            == JsonSerializer.Serialize(profile.TypeRules, ExtensionLoader.Json), "reimport preserves complete reducer configuration");
        var initial = reloaded.Start("conquest1", "fra");
        Check(initial.Rules.Recruitment.Values.SelectMany(p => p.Values).Any(p => p.Template?.Profile.Id == id
            && p.Template.Profile.TypeRules?.PrimaryTypes?.Count == 2), "real recruitment offer carries type policy");
        Check(SessionSave.Decode(SessionSave.Encode(initial.Session), new(initial.Session.ContentRevision, initial.Session.World.ContentRevision,
            initial.Session.Account.ContentRevision)).World.ScenarioId == "conquest1", "actual imported scenario session round trip");
        using var response = JsonDocument.Parse(second.Dispatch("/api/start", "{\"scenario\":\"conquest1\",\"country\":\"fra\"}"));
        Check(response.RootElement.GetProperty("ok").GetBoolean(), "imported scenario starts through public API");
        var rendered = response.RootElement.GetProperty("data").GetProperty("units").EnumerateArray()
            .First(u => u.GetProperty("profile").GetString() == deployed);
        Check(rendered.GetProperty("primaryTypes").GetArrayLength() == 2, "client sends all main types");
        Check(rendered.GetProperty("types").GetArrayLength() == 3, "client sends custom secondary type");
        Check(rendered.GetProperty("unitTypes").EnumerateArray().Count(t => t.GetProperty("primary").GetBoolean()) == 2,
            "detail display marks multiple main types correctly");
        var physical = profile with { TypeRules = profile.TypeRules! with { Stars = new() { Mode = "sum" } } };
        var unit = Ew4Commander.Attach(new() { Profile = physical, Health = physical.MaxHealth }, reloaded.Catalogs.Runtime.Commanders[1].Definition);
        Check(unit.Stars >= 3, "custom secondary commander ability participates when selected");
        return count;
    }
}
