using System.Text.Json.Nodes;
using System.Text.Json;
using Ew4.Mods;
using Ew4.Persistence;

internal static class AnimationCueChecks
{
    public static object RunMod(string root, string output, string modFolder)
    {
        string data = Path.Combine(root, "rewrite/data");
        var baseline = new ModBase(p => File.ReadAllBytes(Path.Combine(data, p)),
            Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(data, p).Replace('\\', '/')));
        var store = new ModStore(baseline, Path.Combine(output, "mods"), Path.Combine(output, "full-mod-profile"));
        var info = store.List().FirstOrDefault(i => i.Key == Path.GetFileName(Path.TrimEndingDirectorySeparator(modFolder)))
            ?? store.Import(modFolder, "animation-full-mod", "animation-full-mod");
        store.Activate(info.Key);
        var manifest = JsonSerializer.Deserialize<ModManifest>(File.ReadAllBytes(Path.Combine(modFolder, "mod.json")), ModFiles.Json)!;
        var content = baseline.Content(store.Read, manifest.Scenarios);
        string scenario = manifest.Scenarios.FirstOrDefault(s => s.StartsWith("conquest", StringComparison.Ordinal)) ?? manifest.Scenarios.Last();
        string? country = scenario.StartsWith("conquest", StringComparison.Ordinal) ? content.Countries.Canonical(content.Battle(scenario).Factions.First().CountryId) : null;
        var game = content.Start(scenario, country);
        var session = SessionSave.Decode(SessionSave.Encode(game.Session), new(game.Session.ContentRevision,
            game.Session.World.ContentRevision, game.Session.Account.ContentRevision));
        if (session.World.Units.Count != game.Session.World.Units.Count) throw new Exception("Full Mod save changed units");
        var result = new { info.Key, info.Version, info.Files, scenario, country,
            units = session.World.Units.Count, cells = session.World.Cells.Count, errors = 0 };
        File.WriteAllText(Path.Combine(output, "full-mod-verification.json"), JsonSerializer.Serialize(result, ModFiles.Json));
        return result;
    }
    public static int Run(string root)
    {
        int checks = 0;
        byte[] Read(string path) => File.ReadAllBytes(Path.Combine(root, "rewrite/data", path));
        var effects = JsonNode.Parse(Read("client/effects.json"))!.AsObject();
        var manifest = JsonNode.Parse(Read("client/manifest.json"))!.AsObject();
        var cues = new JsonObject(); effects["noticeCues"] = cues;
        foreach (var (name, definition) in effects["definitions"]!.AsObject())
            if (definition!.AsArray().All(d => manifest["atlases"]!["eff"]![(string)d!["parameters"]!["image"]!["file"]!] != null))
                cues["effect." + name] = new JsonObject { ["effect"] = name };
        foreach (var (name, value) in effects["timelines"]!.AsObject())
        {
            if (value!.AsArray().Any(e => (string?)e!["type"] == "effect" && (string?)e["name"] is { Length: > 0 } n
                && effects["definitions"]![n] == null)) continue;
            cues["timeline." + name] = new JsonObject { ["timeline"] = name };
        }
        foreach (string path in Directory.GetFiles(Path.Combine(root, "rewrite/data/client/animations"), "*.json"))
        {
            var library = JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
            int batch = 0; var entries = new JsonArray();
            foreach (var clip in library["items"]!.AsArray().Where(i => i!["kind"]!.GetValue<int>() == 0 && i["duration"]!.GetValue<int>() > 1))
            {
                entries.Add(new JsonObject { ["animation"] = new JsonObject { ["library"] = Path.GetFileNameWithoutExtension(path), ["name"] = (string)clip!["name"]! } });
                checks++;
                if (entries.Count == 64) { cues["clips." + Path.GetFileNameWithoutExtension(path) + "." + batch++] = entries; entries = new(); }
            }
            if (entries.Count > 0) cues["clips." + Path.GetFileNameWithoutExtension(path) + "." + batch] = entries;
        }
        // Each Check call has its own resource cache. Split the exhaustive catalog
        // so a Mod's finite notice budget stays enforced.
        foreach (var batch in cues.ToArray().Chunk(200))
        {
            var selected = new JsonObject();
            foreach (var (key, value) in batch) selected[key] = value!.DeepClone();
            effects["noticeCues"] = selected; AnimationCueConfiguration.Check(effects, manifest, Read); checks += selected.Count;
        }
        foreach (var invalid in new JsonObject[] {
            new() { ["timeline"] = "airstrike" }, new() { ["timeline"] = "airborne" },
            new() { ["timeline"] = "antiaircraftfire" }, new() { ["timeline"] = "antiaircraftexp" },
            new() { ["effect"] = "effect_rocketartillery1.xml" }, new() { ["effect"] = "effect_rocketartillery2.xml" },
            new() { ["effect"] = "missing.xml" }, new() { ["effect"] = "effect_build.xml", ["timeline"] = "getrefresh" },
            new() { ["effect"] = "effect_build.xml", ["scale"] = 0 },
            new() { ["animation"] = new JsonObject { ["library"] = "anim_upgrade", ["name"] = "missing" } },
            new() { ["effect"] = "effect_build.xml", ["cell"] = "bad" } })
        {
            effects["noticeCues"] = new JsonObject { ["skill.used"] = invalid };
            try { AnimationCueConfiguration.Check(effects, manifest, Read); throw new Exception("Invalid cue accepted: " + invalid); }
            catch (InvalidDataException) { checks++; }
        }
        return checks;
    }
}
