using System.Text;
using System.Text.Json;
using Ew4.Mods;

internal static class InterfaceTemplateModChecks
{
    public static int Run(string root, string output)
    {
        int checks = 0;
        void Check(bool ok, string label) { checks++; if (!ok) throw new Exception("Template Mod: " + label); }
        string data = Path.Combine(root, "rewrite/data");
        var baseline = new ModBase(p => File.ReadAllBytes(Path.Combine(data, p)), Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(data, p).Replace('\\', '/')));
        var store = new ModStore(baseline, Path.Combine(output, "installed"), Path.Combine(output, "profiles"));
        string project = Path.Combine(output, "project");
        foreach (string file in Directory.EnumerateFiles(Path.Combine(data, "rewrite"), "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(project, "rewrite", Path.GetRelativePath(Path.Combine(data, "rewrite"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(file, target);
        }
        store.Seal(project, "template-check", "内置接口", "1.0", ["conquest1"]);
        var manifest = store.Validate(project);
        Check(manifest.Files.Keys.Any(p => p.EndsWith(".md")), "Markdown registered in package manifest");
        var oldFiles = baseline.Files.Where(p => !p.StartsWith("rewrite/", StringComparison.Ordinal)
            || p is "rewrite/extension.json" or "rewrite/geography.json" or "rewrite/map-colors.json" or "rewrite/diplomacy.json" or "rewrite/army-capacity.json").ToArray();
        byte[] OldRead(string p) => p == "rewrite/extension.json" ? Ew4.Legacy.ExtensionTemplates.Normalize(baseline.Read(p), baseline.Read)
            : oldFiles.Contains(p) ? baseline.Read(p) : throw new FileNotFoundException(p);
        var oldBase = new ModBase(OldRead, oldFiles);
        string oldProject = Path.Combine(output, "old-project"); Directory.CreateDirectory(Path.Combine(oldProject, "rewrite"));
        File.WriteAllBytes(Path.Combine(oldProject, "rewrite/extension.json"), OldRead("rewrite/extension.json"));
        var oldStore = new ModStore(oldBase, Path.Combine(output, "old-installed"), Path.Combine(output, "old-profiles"));
        oldStore.Seal(oldProject, "template-check", "旧工程", "1.0", ["conquest1"]);
        Check(oldStore.Validate(oldProject).LogicRevision == manifest.LogicRevision, "adding all empty templates preserves old Mod logic identity");
        Check(store.Validate(oldProject).LogicRevision == manifest.LogicRevision, "old Mod remains valid with newly inherited blank templates");
        string index = Path.Combine(project, "rewrite/README.md");
        File.AppendAllText(index, "\n修改说明，不修改规则。\n");
        store.Seal(project, "template-check", "内置接口", "1.1", ["conquest1"]);
        var docs = store.Validate(project);
        Check(manifest.LogicRevision == docs.LogicRevision, "Markdown edit does not change rules");
        string empty = Path.Combine(project, "rewrite/definitions/skills.json");
        File.WriteAllText(empty, " [  ] \n");
        store.Seal(project, "template-check", "内置接口", "1.2", ["conquest1"]);
        Check(store.Validate(project).LogicRevision == manifest.LogicRevision, "blank formatting does not change rules");
        File.WriteAllText(Path.Combine(project, "rewrite/definitions/legacy-skill-parameters.json"), "{\"schema\":1,\"skills\":{\"ew4.skill.4\":{\"multiplier\":2.5}}}");
        store.Seal(project, "template-check", "内置接口", "2.0", ["conquest1"]);
        var changed = store.Validate(project);
        Check(changed.LogicRevision != manifest.LogicRevision, "filled interface changes rules");
        var imported = store.Import(project, "ignored", "ignored"); store.Activate(imported.Key);
        Check(baseline.Content(store.Read, ["conquest1"]).Extensions.LegacySkills!.Multiplier(4) == 2.5f, "filled file imported through actual ModStore");
        string archive = Path.Combine(output, "interfaces.ew4mod"); store.Export(imported.Key, archive);
        var other = new ModStore(baseline, Path.Combine(output, "reimported"), Path.Combine(output, "reprofiles"));
        var reimported = other.Import(archive, "ignored", "ignored"); other.Activate(reimported.Key);
        Check(reimported.LogicRevision == imported.LogicRevision, "export/reimport retains rules");
        Check(other.Read("rewrite/README.md").SequenceEqual(File.ReadAllBytes(index)), "export/reimport retains Markdown bytes");
        using var response = JsonDocument.Parse(other.Dispatch("/api/start", "{\"scenario\":\"conquest1\",\"country\":\"fra\"}"));
        Check(response.RootElement.GetProperty("ok").GetBoolean(), "actual API opening with filled template");
        return checks;
    }
}
