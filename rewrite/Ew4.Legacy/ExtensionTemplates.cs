using System.Text;
using System.Text.Json;
using Ew4.Core;

namespace Ew4.Legacy;

// Only explicitly opted-in manifests treat empty JSON files as inherited defaults.
// Existing Mods keep their original validation and byte-based revision behavior.
public static class ExtensionTemplates
{
    public static bool Empty(byte[] data)
    {
        var value = ExtensionLoader.ParseJson<JsonElement>(data);
        return value.ValueKind == JsonValueKind.Object && !value.EnumerateObject().Any()
            || value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 0;
    }

    public static bool Inherited(string path, byte[] data) => Empty(data) || NumericDefaultTemplates.Unchanged(path, data);

    public static bool Enabled(byte[] manifest)
    {
        var root = ExtensionLoader.ParseJson<JsonElement>(manifest);
        return root.ValueKind == JsonValueKind.Object && root.EnumerateObject().Any(p =>
            p.Name.Equals("emptyTemplates", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.True);
    }

    public static byte[] Normalize(byte[] manifest, Func<string, byte[]> read)
    {
        if (!Enabled(manifest)) return manifest;
        var replacements = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase) { ["emptyTemplates"] = null };
        var root = ExtensionLoader.ParseJson<JsonElement>(manifest);
        bool IsEmpty(string path)
        {
            if (!ExtensionLoader.PathValid(path) || !path.EndsWith(".json", StringComparison.Ordinal))
                throw new RuleViolation("extension.path", path);
            return Inherited(path, read(path));
        }
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name.Equals("scripts", StringComparison.OrdinalIgnoreCase))
            {
                if (property.Value.ValueKind == JsonValueKind.Array && property.Value.GetArrayLength() == 0) replacements[property.Name] = null;
                continue;
            }
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                if (IsEmpty(property.Value.GetString()!)) replacements[property.Name] = null;
            }
            else if (property.Value.ValueKind == JsonValueKind.Array)
            {
                var paths = property.Value.EnumerateArray().Select(p => p.GetString()!).ToArray();
                var active = paths.Where(p => !IsEmpty(p)).ToArray();
                if (active.Length != paths.Length || active.Length == 0)
                    replacements[property.Name] = active.Length == 0 ? null : JsonSerializer.SerializeToUtf8Bytes(active);
            }
        }
        // Retain the original whitespace, property order and numeric spelling of
        // active fields, so adding blank templates need not change old revisions.
        var reader = new Utf8JsonReader(manifest);
        reader.Read();
        var spans = new List<(string Name, int Start, int Value, int End)>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString()!;
            int start = (int)reader.TokenStartIndex;
            reader.Read(); int value = (int)reader.TokenStartIndex;
            reader.Skip(); spans.Add((name, start, value, (int)reader.BytesConsumed));
        }
        if (spans.Count == 0) return manifest;
        using var output = new MemoryStream();
        output.Write(manifest.AsSpan(0, spans[0].Start));
        bool first = true;
        for (int i = 0; i < spans.Count; i++)
        {
            var span = spans[i];
            bool changed = replacements.TryGetValue(span.Name, out var replacement);
            if (changed && replacement == null) continue;
            if (!first)
            {
                if (i > 0) output.Write(manifest.AsSpan(spans[i - 1].End, span.Start - spans[i - 1].End));
                else output.Write(Encoding.UTF8.GetBytes(","));
            }
            output.Write(manifest.AsSpan(span.Start, (changed ? span.Value : span.End) - span.Start));
            if (changed) output.Write(replacement!);
            first = false;
        }
        output.Write(manifest.AsSpan(spans[^1].End));
        return output.ToArray();
    }
}
