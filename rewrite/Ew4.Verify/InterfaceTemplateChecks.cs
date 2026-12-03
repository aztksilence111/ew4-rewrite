using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ew4.Client;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Persistence;

internal static class InterfaceTemplateChecks
{
    public static int Run(string root)
    {
        int checks = 0;
        void Check(bool value, string label) { checks++; if (!value) throw new Exception("Interface templates: " + label); }
        void Reject(Action action, string label) {
            try { action(); } catch (Exception e) when (e is RuleViolation or JsonException or FileNotFoundException) { checks++; return; }
            throw new Exception("Interface templates accepted " + label);
        }
        string data = Path.Combine(root, "rewrite/data");
        byte[] Base(string p) => File.ReadAllBytes(Path.Combine(data, p.StartsWith("data/", StringComparison.Ordinal) ? "legacy/" + p[5..] : p));
        byte[] manifest = Base("rewrite/extension.json");
        var definitions = JsonNode.Parse(manifest)!.AsObject();
        var references = definitions.Where(p => p.Key is not ("schema" or "apiVersion" or "emptyTemplates" or "scripts")).ToArray();
        var manifestType = typeof(ExtensionLoader).GetNestedType("Manifest", System.Reflection.BindingFlags.NonPublic)!;
        var fields = manifestType.GetProperties().Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name))
            .Where(p => p is not ("schema" or "apiVersion" or "emptyTemplates" or "scripts")).ToArray();
        Check(fields.Length == 32 && fields.Order().SequenceEqual(references.Select(p => p.Key).Order()), "all supported registration fields are present");
        foreach (var reference in references)
        {
            var paths = reference.Value is JsonArray array ? array.Select(n => n!.GetValue<string>()) : [reference.Value!.GetValue<string>()];
            foreach (string path in paths)
            {
                Check(File.Exists(Path.Combine(data, path)), "bundled configuration " + path);
                Check(File.Exists(Path.ChangeExtension(Path.Combine(data, path), ".md")), "adjacent Markdown " + path);
                if (reference.Key is not ("geography" or "mapColors")) Check(ExtensionTemplates.Inherited(path, Base(path)), "new interface inherits default rules " + path);
            }
        }
        Check(File.Exists(Path.Combine(data, "rewrite/README.md")), "local interface index");
        const string old = "{\n  \"schema\": 1,\n  \"apiVersion\": 3,\n  \"geography\": \"rewrite/geography.json\",\n  \"mapColors\": \"rewrite/map-colors.json\"\n}\n";
        var normalized = ExtensionTemplates.Normalize(manifest, Base);
        Check(Encoding.UTF8.GetString(normalized) == old, "empty registration preserves exact historical manifest bytes");
        byte[] Prior(string p) => p == "rewrite/extension.json" ? Encoding.UTF8.GetBytes(old) : Base(p);
        var before = new ClientContent(Prior, ["conquest1.btl"]);
        var after = new ClientContent(Base, ["conquest1.btl"]);
        Check(before.Extensions.Revision == after.Extensions.Revision, "empty placeholders preserve extension identity");
        Check(before.Catalogs.Runtime.DefinitionRevision == after.Catalogs.Runtime.DefinitionRevision, "empty placeholders preserve effective catalog");
        var first = before.Start("conquest1", "fra", null, null, null, 123, 456);
        var second = after.Start("conquest1", "fra", null, null, null, 123, 456);
        Check(first.Session.ContentRevision == second.Session.ContentRevision && first.Session.World.ContentRevision == second.Session.World.ContentRevision,
            "empty placeholders preserve scenario and session content revisions");
        Check(WorldSave.Encode(first.Session.World).SequenceEqual(WorldSave.Encode(second.Session.World)), "same opening state and RNG");
        Check(after.Extensions.Bus.Skills.Count == 0 && after.Extensions.LegacySkills == null && after.Extensions.UnitTypes == null
            && after.Extensions.CommanderAbilities == null && after.Extensions.HeadquartersPresentation == null
            && after.Extensions.CommanderSkins == null && after.Extensions.Stories == null, "empty features do not activate defaults or replace screens");
        var overrides = new Dictionary<string, byte[]>();
        byte[] Read(string p) => overrides.TryGetValue(p, out var value) ? value : Base(p);
        void Set(string p, string value) => overrides[p] = Encoding.UTF8.GetBytes(value);
        Set("rewrite/definitions/legacy-skill-parameters.json", "{\"schema\":1,\"skills\":{\"ew4.skill.4\":{\"multiplier\":2.5}}}");
        var tuned = new ClientContent(Read, ["conquest1.btl"]);
        Check(tuned.Extensions.LegacySkills!.Multiplier(4) == 2.5f && tuned.Extensions.Revision != after.Extensions.Revision, "fill registered parameter file without editing manifest");
        Check(tuned.Catalogs.Runtime.SkillParameters!.Multiplier(4) == 2.5f, "filled template reaches runtime parameters");
        overrides.Clear();
        Set("rewrite/definitions/skills.json", "[{\"id\":\"demo.composed\",\"nativeEffects\":[{\"type\":\"ew4.skill.4\",\"parameters\":{\"multiplier\":2}}]}]");
        Set("rewrite/definitions/commander-bindings.json", "[{\"target\":\"ew4.commander.1\",\"mode\":\"append\",\"skills\":[{\"id\":\"demo.composed\",\"instanceId\":\"demo.slot\"}]}]");
        var composed = new ClientContent(Read, ["conquest1.btl"]);
        Check(composed.Catalogs.Runtime.Commanders[1].Definition.HasSkill(4), "fill skill and binding without changing registration");
        overrides.Clear();
        Set("rewrite/unit-types.json", "{\"schema\":1,\"types\":{},\"profiles\":{}}");
        Check(ExtensionLoader.Load(Read).UnitTypes != null, "populated schema object uses normal validator");
        overrides.Clear();
        Set("rewrite/definitions/skills.json", "[{\"id\":\"broken.skill\",\"typo\":1}]");
        Reject(() => ExtensionLoader.Load(Read), "unknown populated fields");
        Set("rewrite/definitions/skills.json", "null"); Reject(() => ExtensionLoader.Load(Read), "null is not empty");
        Set("rewrite/definitions/skills.json", ""); Reject(() => ExtensionLoader.Load(Read), "zero bytes are not empty");
        Set("rewrite/definitions/skills.json", "{\"a\":1,\"a\":2}"); Reject(() => ExtensionLoader.Load(Read), "duplicate keys");
        overrides.Clear();
        Reject(() => ExtensionLoader.Load(p => p == "rewrite/definitions/skills.json" ? throw new FileNotFoundException(p) : Base(p)), "missing referenced template");
        Set("rewrite/commander-skins.json", "[]"); Reject(() => ExtensionLoader.Load(Read), "skin array is not a valid empty object"); overrides.Clear();
        Set("rewrite/extension.json", "{\"schema\":1,\"apiVersion\":2,\"emptyTemplates\":true}");
        Reject(() => ExtensionLoader.Load(Read), "template mode requires API 3"); overrides.Clear();
        Set("rewrite/extension.json", "{\"schema\":1,\"apiVersion\":3,\"legacySkillParameters\":\"rewrite/definitions/legacy-skill-parameters.json\"}");
        Set("rewrite/definitions/legacy-skill-parameters.json", "{}");
        Reject(() => ExtensionLoader.Load(Read), "legacy manifest still rejects an untyped empty parameter object");
        foreach (string fixture in new[] {
            "{\"emptyTemplates\":true,\"schema\":1,\"apiVersion\":3}",
            "{\"schema\":1,\"emptyTemplates\":true,\"apiVersion\":3}",
            "{\"schema\":1,\"apiVersion\":3,\"emptyTemplates\":true}" })
        {
            var result = JsonNode.Parse(ExtensionTemplates.Normalize(Encoding.UTF8.GetBytes(fixture), Base))!.AsObject();
            Check(result.Count == 2 && (int)result["apiVersion"]! == 3, "remove first/middle/last property without breaking JSON");
        }
        return checks;
    }
}
