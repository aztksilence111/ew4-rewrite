using System.Globalization;
using System.Text.Json.Nodes;

namespace Ew4.Mods;

internal static class AnimationCueConfiguration
{
    internal static void Check(JsonObject effects, JsonObject manifest, Func<string, byte[]> read)
    {
        if (effects["noticeCues"] == null) return;
        if (effects["noticeCues"] is not JsonObject cues || cues.Count > 256)
            throw new InvalidDataException("Invalid animation notice cues");
        var libraries = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var timelines = effects["timelines"]!.AsObject();
        var definitions = effects["definitions"]!.AsObject();
        void Animation(string library, string name)
        {
            ModFiles.PathName(library);
            if (!libraries.TryGetValue(library, out var names))
            {
                var resource = ModFiles.Object(read("client/animations/" + library + ".json"));
                ResourceValidation.CheckAnimation(resource);
                names = resource["items"]!.AsArray().Select(i => (string)i!["name"]!).ToHashSet(StringComparer.Ordinal);
                foreach (var texture in resource["atlas"]!["textures"]!.AsArray())
                    read("client/images/" + (string)texture!["name"]!);
                libraries.Add(library, names);
            }
            if (!names.Contains(name)) throw new InvalidDataException("Animation cue clip missing: " + library + "/" + name);
        }
        void Effect(string name)
        {
            if (definitions[name] is not JsonArray emitters) throw new InvalidDataException("Animation cue effect missing: " + name);
            foreach (var emitter in emitters)
            {
                string image = (string)emitter!["parameters"]!["image"]!["file"]!;
                if (manifest["atlases"]?["eff"]?[image] == null)
                    throw new InvalidDataException("Animation cue particle image missing: " + image);
            }
        }
        foreach (var (kind, value) in cues)
        {
            if (string.IsNullOrWhiteSpace(kind) || kind.Length > 128) throw new InvalidDataException("Invalid animation notice kind");
            var entries = value is JsonArray array ? array.ToArray() : new[] { value };
            if (entries.Length is < 1 or > 64) throw new InvalidDataException("Invalid animation cue count: " + kind);
            foreach (var entry in entries)
            {
                if (entry is not JsonObject cue) throw new InvalidDataException("Invalid animation cue: " + kind);
                if (new[] { "effect", "timeline", "animation" }.Count(k => cue[k] != null) != 1)
                    throw new InvalidDataException("Animation cue needs one resource: " + kind);
                foreach (string field in new[] { "x", "y", "scale" })
                    if (cue[field] is { } number && (!double.TryParse(number.ToString(), CultureInfo.InvariantCulture, out double parsed)
                        || !double.IsFinite(parsed) || Math.Abs(parsed) > 10000 || field == "scale" && parsed <= 0))
                        throw new InvalidDataException("Invalid animation cue geometry: " + kind);
                foreach (var (field, allowed) in new[] {
                    ("unit", new[] { "subject", "target" }), ("cell", new[] { "subject", "value" }),
                    ("layer", new[] { "ground", "air", "foreground" }) })
                    if (cue[field] is { } selector && !allowed.Contains(selector.ToString(), StringComparer.Ordinal))
                        throw new InvalidDataException("Invalid animation cue selector: " + field);
                foreach (string field in new[] { "profile", "category" })
                    if (cue[field] != null && (cue[field] is not JsonValue text || !text.TryGetValue<string>(out string? filter)
                        || string.IsNullOrWhiteSpace(filter) || filter.Length > 128))
                        throw new InvalidDataException("Invalid animation cue filter: " + field);
                if (cue["effect"] is { } effect) Effect(effect.GetValue<string>());
                if (cue["animation"] is { } animation)
                    Animation(animation["library"]!.GetValue<string>(), animation["name"]!.GetValue<string>());
                if (cue["timeline"] is { } timeline)
                {
                    string name = timeline.GetValue<string>();
                    if (timelines[name] is not JsonArray events) throw new InvalidDataException("Animation cue timeline missing: " + name);
                    foreach (var item in events)
                    {
                        switch ((string?)item!["type"])
                        {
                            case "effect":
                                if ((string?)item["name"] is { Length: > 0 } particle) Effect(particle);
                                break;
                            case "animation": Animation((string)item["res"]!, (string)item["name"]!); break;
                            case "image":
                                if (manifest["atlases"]?["eff"]?[(string)item["name"]!] == null)
                                    throw new InvalidDataException("Animation cue image missing: " + item["name"]);
                                break;
                        }
                    }
                }
            }
        }
    }
}
