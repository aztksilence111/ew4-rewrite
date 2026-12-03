using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ew4.Client;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Persistence;

internal static class NumericDefaultChecks
{
    public static object Run(string root, string? modFolder = null)
    {
        int checks = 0, reads = 0;
        void Check(bool ok, string label) { checks++; if (!ok) throw new Exception("Numeric settings: " + label); }
        byte[] Base(string path) { reads++; return File.ReadAllBytes(Path.Combine(root, "rewrite/data", path.StartsWith("data/") ? "legacy/" + path[5..] : path)); }
        const string skillsPath = SkillSettings.Path, itemsPath = EquipmentSettings.Path;
        var changes = new Dictionary<string, byte[]>();
        byte[] Read(string p) => changes.TryGetValue(p, out var value) ? value : Base(p);
        void Set(string p, JsonNode value) => changes[p] = Encoding.UTF8.GetBytes(value.ToJsonString());
        byte[] Blank(string p) => p is skillsPath or itemsPath ? "[]"u8.ToArray() : Base(p);
        var prior = new ClientContent(Blank, ["conquest1.btl"]);
        var current = new ClientContent(Read, ["conquest1.btl"]);
        var items = JsonNode.Parse(Base(itemsPath))!.AsArray();
        var skills = JsonNode.Parse(Base(skillsPath))!.AsArray();
        Check(items.Count == 54 && skills.Count == 29, "54 equipment rows and 29 named skill rows");
        Check(items.Sum(n => n!["LegacyIds"]!.AsArray().Count + 1) == 228, "all 228 actual IDs retained");
        Check(current.Extensions.ItemBindings.Count == 0 && current.Extensions.LegacySkills == null && current.Extensions.EquipmentSettings == null, "baseline settings remain inert");
        foreach (var pair in current.Catalogs.Runtime.Items)
        {
            Check(prior.Catalogs.Runtime.Items[pair.Key] == pair.Value, "baseline equipment unchanged " + pair.Key);
            Check(current.Catalogs.Items.Items[pair.Key].Equipment == pair.Value, "HQ and battle agree " + pair.Key);
            Check(current.Catalogs.Items.Items[pair.Key].Price == prior.Catalogs.Items.Items[pair.Key].Price, "original price " + pair.Key);
        }
        Check(current.ItemDisplayIds.Count == 228 && current.ItemDisplayIds.Values.Distinct().Count() == 54, "aliases stay merged");
        var before = prior.Start("conquest1", "fra", null, null, null, 123, 456);
        var after = current.Start("conquest1", "fra", null, null, null, 123, 456);
        Check(WorldSave.Encode(before.Session.World).SequenceEqual(WorldSave.Encode(after.Session.World)), "same world and RNG");
        Check(SessionSave.Encode(before.Session).SequenceEqual(SessionSave.Encode(after.Session)), "same full session and account");
        Check(prior.Catalogs.Accounts.SourceRevision == current.Catalogs.Accounts.SourceRevision, "same account identity");
        foreach (var node in items)
        {
            // Changing only documentation activates the row and proves all displayed
            // numeric defaults reproduce actual runtime effects, including flag/XP items.
            var row = node!.DeepClone(); row["Description"] = "numeric audit";
            var setting = new EquipmentSettings(ExtensionLoader.ParseJson<EquipmentSetting[]>(Encoding.UTF8.GetBytes(new JsonArray(row).ToJsonString())));
            foreach (int id in new[] { row["Id"]!.GetValue<int>() }.Concat(row["LegacyIds"]!.AsArray().Select(v => v!.GetValue<int>())))
            {
                var actual = current.Catalogs.Runtime.Items[id];
                Check(setting.Apply(actual) == actual, "editable row shows effective original attributes " + id);
            }
        }
        JsonObject Item(int id) => items.Single(n => n!["Id"]!.GetValue<int>() == id)!.AsObject();
        var tent = Item(8); tent["Name"] = "数值测试帐篷"; tent["FieldHealing"] = 37; tent["AttackBonus"] = 3; tent["DefenseBonus"] = 2; tent["Price"] = 250;
        Set(itemsPath, items);
        var tuned = new ClientContent(Read, ["conquest1.btl"]);
        foreach (int id in new[] { 8, 10801, 10802, 10803 })
        {
            var effects = Ew4Commander.Resolve(new Commander { Id = "audit", Items = [tuned.Catalogs.Runtime.Items[id]] }, "infantry");
            Check(effects.FieldHealing == 37 && effects.AttackEquipment == 3 && effects.DefenseEquipment == 2, "multiple numeric attributes apply " + id);
            Check(tuned.Catalogs.Items.Items[id].Price == 250 && tuned.EquipmentName(id, "") == "数值测试帐篷", "group name and price " + id);
            Check(tuned.ItemDisplayIds["ew4.item." + id] == "ew4.item.8", "numeric group stays merged " + id);
        }
        Check(tuned.Extensions.Revision != current.Extensions.Revision, "modified settings change rules identity");
        tent["LegacyIds"] = new JsonArray(); Set(itemsPath, items);
        var split = new ClientContent(Read, ["conquest1.btl"]);
        Check(split.Catalogs.Runtime.Items[10801].Value == 4 && split.ItemDisplayIds["ew4.item.8"] != split.ItemDisplayIds["ew4.item.10801"], "single ID can split without deleting aliases");
        changes.Clear();
        var composite = JsonNode.Parse(Base(itemsPath))!.AsArray();
        var rifle = composite.Single(n => n!["Id"]!.GetValue<int>() == 20)!;
        rifle["RankExperiencePercent"] = 200; rifle["TitleExperiencePercent"] = 250; rifle["FireImmune"] = true;
        Set(itemsPath, composite);
        var experience = new ClientContent(Read, ["conquest1.btl"]);
        var experienceOwned = experience.Catalogs.Accounts.FromDefinition(1, "numeric.xp") with { Items = ["ew4.item.20"] };
        var experienceRuntime = experience.Catalogs.Accounts.DeploymentRules(experience.Catalogs.Combat).Resolve(experienceOwned, "fra").Runtime;
        Check(experienceRuntime.RankExperiencePercent == 200 && experienceRuntime.TitleExperiencePercent == 250, "multiple XP attributes enter actual roster deployment");
        Check(experience.Catalogs.Runtime.Items[20].HasEffect(Ew4Commander.Effect(16)), "additional boolean effect retained with numeric effects"); changes.Clear();
        var spy = skills.Single(n => n!["Id"]!.GetValue<int>() == 4)!; spy["Multiplier"] = 2.5; spy["Name"] = "强化间谍";
        Set(skillsPath, skills); tuned = new ClientContent(Read, ["conquest1.btl"]);
        Check(tuned.Catalogs.Runtime.SkillParameters!.Multiplier(4) == 2.5f && tuned.Label("name_skill_05") == "强化间谍", "named skill row reaches runtime and interface");
        Check(tuned.Catalogs.Runtime.SkillParameters.Bonus(6) == 2, "other skills retained");
        Set("rewrite/definitions/legacy-skill-parameters.json", JsonNode.Parse("{\"schema\":1,\"skills\":{\"ew4.skill.4\":{\"multiplier\":3}}}")!);
        Check(ExtensionLoader.Load(Read).LegacySkills!.Multiplier(4) == 3, "explicit legacy override precedence"); changes.Clear();

        var customItems = JsonNode.Parse(Base("legacy/items.json"))!;
        customItems["items"]!.AsArray().Single(n => n!["id"]!.GetValue<int>() == 20)!["value"] = 99;
        Set("data/items.json", customItems); Set("legacy/items.json", customItems);
        var catalog = JsonNode.Parse(Base("legacy/catalog.json"))!;
        var xml = System.Xml.Linq.XDocument.Parse(Encoding.UTF8.GetString(Base("original/def_item.xml")));
        xml.Root!.Elements("item").Single(n => (int)n.Attribute("id")! == 20).SetAttributeValue("value", 99);
        byte[] xmlBytes = Encoding.UTF8.GetBytes(xml.ToString()); changes["original/def_item.xml"] = xmlBytes;
        catalog["source_sha256"]!["def_item.xml"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(xmlBytes));
        Set("data/catalog.json", catalog); Set("legacy/catalog.json", catalog);
        Check(new ClientContent(Read, ["conquest1.btl"]).Catalogs.Runtime.Items[20].Value == 99, "default table does not reset imported Mod values"); changes.Clear();

        void Reject(string path, JsonNode value, string label)
        {
            Set(path, value);
            try { var ext = ExtensionLoader.Load(Read); ext.ConfigureRuntime(current.Catalogs.Runtime); }
            catch (Exception e) when (e is RuleViolation or JsonException) { checks++; changes.Clear(); return; }
            throw new Exception("Numeric settings accepted " + label);
        }
        var bad = JsonNode.Parse(Base(itemsPath))!.AsArray(); bad[0]!["AttackBonus"] = -1; Reject(itemsPath, bad, "negative value");
        bad = JsonNode.Parse(Base(itemsPath))!.AsArray(); bad[0]!["Typo"] = 1; Reject(itemsPath, bad, "unknown field");
        bad = JsonNode.Parse(Base(itemsPath))!.AsArray(); bad[1]!["LegacyIds"]!.AsArray().Add(0); Reject(itemsPath, bad, "duplicate ID");
        bad = JsonNode.Parse(Base(itemsPath))!.AsArray(); bad[0]!["Skills"] = JsonNode.Parse("[{\"id\":\"missing.skill\",\"instanceId\":\"missing\"}]"); Reject(itemsPath, bad, "unknown skill");
        bad = JsonNode.Parse(Base(itemsPath))!.AsArray(); bad[0]!["Id"] = 999999; Reject(itemsPath, bad, "unknown item");
        var badSkill = JsonNode.Parse(Base(skillsPath))!.AsArray(); badSkill[0]!["Percent"] = 2; Reject(skillsPath, badSkill, "unsupported skill field");

        // Prove Lua references in the new row go through the existing item runtime.
        string example = Path.Combine(root, "rewrite/mod-kit/examples/equipment-settings");
        var files = Directory.EnumerateFiles(Path.Combine(example, "rewrite"), "*", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(example, p).Replace('\\', '/'), File.ReadAllBytes);
        byte[] Example(string p) => files.TryGetValue(p, out var bytes) ? bytes : Base(p);
        var lua = new ClientContent(Example, ["conquest1.btl"]); var bus = lua.Extensions.Bus;
        Check(lua.ItemDisplayIds["ew4.item.10801"] == "ew4.item.8", "group Lua reference does not expose redundant aliases");
        var owned = lua.Catalogs.Accounts.FromDefinition(1, "numeric.lua") with { Items = ["ew4.item.8"] };
        var account = new PlayerAccount { Id = "local", ContentRevision = lua.Catalogs.Accounts.SourceRevision, Medals = 12345,
            Roster = [owned], Inventory = new Dictionary<string, long> { ["ew4.item.8"] = 1, ["ew4.item.13"] = 2 } };
        var start = lua.Start("conquest1", "fra", account);
        var target = start.Session.World.Units.First(u => RosterDeployment.CanDeploy(start.Session, u.Id, owned.Id, start.Rules.Roster));
        var deployed = RosterDeployment.Deploy(start.Session, start.Session.Revision, target.Id, owned.Id, start.Rules.Roster).State;
        UnitState Unit(GameSession state) => state.World.Units.Single(u => u.Id == target.Id);
        Check(Math.Abs(bus.Modify("combat.modify_incoming_damage", "damage_multiplier", 100, Unit(deployed).Combatant, target.Combatant, new(1)) - 96) < .0001,
            "Lua passive referenced by equipment row executes");
        var wounded = deployed with { World = deployed.World with { Units = deployed.World.Units.Select(u => u.Id == target.Id
            ? u with { Acted = true, RemainingMovement = 0, Combatant = u.Combatant with { Health = 1 } } : u).ToArray() } };
        SessionChange Use(GameSession state) => ConsumableItems.Use(state, state.Revision, target.Id, "ew4.item.13", lua.Catalogs.Items.Rules(), start.Rules.Training, bus);
        var first = Use(wounded).State; var second = Use(first).State;
        Check(Unit(first).Combatant.Health == 22 && Unit(second).Combatant.Health == 44, "Lua consumable with saved counter");
        Check(!second.Account.Inventory.ContainsKey("ew4.item.13") && Unit(second).Acted && Unit(second).RemainingMovement == 0, "inventory decremented once and action preserved");
        var restored = SessionSave.Decode(SessionSave.Encode(second), new(second.ContentRevision, second.World.ContentRevision, second.Account.ContentRevision));
        Check(restored.World.ExtensionState[target.Id + "/item.13.medicine/uses"] == 2, "new row Lua state survives save and load");

        int fileReads = reads; var watch = Stopwatch.StartNew();
        for (int i = 0; i < 1000; i++)
        {
            _ = Ew4Commander.Resolve(new Commander { Id = "cache.audit", Items = [tuned.Catalogs.Runtime.Items[20]] }, "infantry");
            _ = tuned.Catalogs.Runtime.SkillParameters!.Multiplier(4);
        }
        watch.Stop(); Check(reads == fileReads, "rule calls perform no content reads");
        int modChecks = 0;
        if (modFolder != null)
        {
            byte[] Mod(string p) { string path = Path.Combine(modFolder, p.StartsWith("data/") ? "legacy/" + p[5..] : p); return File.Exists(path) ? File.ReadAllBytes(path) : Base(p); }
            byte[] ModWithDefaults(string p)
            {
                if (p != "rewrite/extension.json") return p is skillsPath or itemsPath ? Base(p) : Mod(p);
                string text = Encoding.UTF8.GetString(Mod(p));
                var manifest = JsonNode.Parse(text)!.AsObject();
                var additions = new List<string>();
                if (!manifest.ContainsKey("emptyTemplates")) additions.Add("\"emptyTemplates\":true");
                if (!manifest.ContainsKey("equipmentSettings")) additions.Add("\"equipmentSettings\":\"" + itemsPath + "\"");
                if (!manifest.ContainsKey("skillSettings")) additions.Add("\"skillSettings\":\"" + skillsPath + "\"");
                if (additions.Count == 0) return Encoding.UTF8.GetBytes(text);
                int end = text.LastIndexOf('}'); while (end > 0 && char.IsWhiteSpace(text[end - 1])) end--;
                return Encoding.UTF8.GetBytes(text[..end] + "," + string.Join(',', additions) + text[end..]);
            }
            var scenarios = Directory.EnumerateFiles(Path.Combine(root, "rewrite/data/original"), "*.btl")
                .Concat(Directory.EnumerateFiles(Path.Combine(modFolder, "original"), "*.btl"))
                .Select(Path.GetFileNameWithoutExtension).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
            var modBefore = new ClientContent(Mod, scenarios); var modAfter = new ClientContent(ModWithDefaults, scenarios);
            Check(modBefore.Catalogs.Runtime.Items.All(p => p.Value == modAfter.Catalogs.Runtime.Items[p.Key]), "real Mod equipment retained"); modChecks++;
            Check(modBefore.Extensions.Revision == modAfter.Extensions.Revision, "real Mod effective extension identity retained"); modChecks++;
            var factions = modBefore.Battle("conquest7").Factions;
            string country = (factions.FirstOrDefault(f => f.CountryId.Contains("yunnan", StringComparison.OrdinalIgnoreCase)
                || modBefore.Countries.Countries.TryGetValue(modBefore.Countries.Canonical(f.CountryId), out var definition) && definition.Name.Contains("云南")) ?? factions.First()).CountryId;
            var modStartBefore = modBefore.Start("conquest7", country, null, null, null, 123, 456);
            var modStartAfter = modAfter.Start("conquest7", country, null, null, null, 123, 456);
            Check(SessionSave.Encode(modStartBefore.Session).SequenceEqual(SessionSave.Encode(modStartAfter.Session)), "real Mod full opening, story, skills and RNG retained"); modChecks++;
        }
        return new { numericSettingsChecks = checks, realModChecks = modChecks, cachedCalls = 2000, cachedFileReads = 0,
            cachedMilliseconds = watch.Elapsed.TotalMilliseconds, errors = 0 };
    }
}
