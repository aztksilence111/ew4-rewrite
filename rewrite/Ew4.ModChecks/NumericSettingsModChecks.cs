using System.Text.Json;
using Ew4.Mods;

internal static class NumericSettingsModChecks
{
    internal static int Run(string root, string output)
    {
        int checks = 0;
        void Check(bool ok, string label) { checks++; if (!ok) throw new Exception("Numeric settings Mod: " + label); }
        string data = Path.Combine(root, "rewrite/data");
        var baseline = new ModBase(p => File.ReadAllBytes(Path.Combine(data, p)), Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(data, p).Replace('\\', '/')));
        var store = new ModStore(baseline, Path.Combine(output, "installed"), Path.Combine(output, "profiles"));
        string project = Path.Combine(output, "project"), example = Path.Combine(root, "rewrite/mod-kit/examples/equipment-settings");
        foreach (string file in Directory.EnumerateFiles(example, "*", SearchOption.AllDirectories))
        {
            string destination = Path.Combine(project, Path.GetRelativePath(example, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(file, destination);
        }
        store.Seal(project, "numeric-settings", "装备完整属性", "1.0", ["conquest1"]);
        var imported = store.Import(project, "ignored", "ignored"); store.Activate(imported.Key);
        var content = baseline.Content(store.Read, ["conquest1"]);
        Check(content.Catalogs.Items.Items[8].Price == 250 && content.Catalogs.Items.Items[10801].Price == 250, "HQ and battle price overrides imported");
        Check(content.Catalogs.Runtime.Items[8].SkillSlots!.Single().Id == "example.equipment.ward", "equipment row resolves Lua skill definition");
        Check(content.Catalogs.Runtime.Items[13].UseSkill!.Id == "example.equipment.medicine", "consumable useSkill imported");
        using (var response = JsonDocument.Parse(store.Dispatch("/api/commerce", "{}")))
        {
            Check(response.RootElement.GetProperty("ok").GetBoolean(), "actual commerce endpoint");
            var items = response.RootElement.GetProperty("data").GetProperty("items");
            var item = items.EnumerateArray().Single(e => e.GetProperty("id").GetString() == "ew4.item.8");
            Check(item.GetProperty("name").GetString() == "战地帐篷" && item.GetProperty("price").GetInt64() == 250, "actual shop displays configured name and price");
            Check(item.GetProperty("description").GetString()!.Contains("防御增加2"), "actual item description configured");
        }
        string archive = Path.Combine(output, "numeric-settings.ew4mod"); store.Export(imported.Key, archive);
        var other = new ModStore(baseline, Path.Combine(output, "reimported"), Path.Combine(output, "reprofiles"));
        var copy = other.Import(archive, "ignored", "ignored"); other.Activate(copy.Key);
        Check(copy.LogicRevision == imported.LogicRevision, "export/reimport retains effective rule identity");
        Check(other.Read("rewrite/EquipmentSettings.json").SequenceEqual(File.ReadAllBytes(Path.Combine(project, "rewrite/EquipmentSettings.json"))), "full row bytes preserved");
        Check(baseline.Content(other.Read, ["conquest1"]).Catalogs.Runtime.Items[8].AdditionalEffects!.Count == 1, "composite numeric effects retained after archive import");
        return checks;
    }
}
