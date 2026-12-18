using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ew4.Mods;

// Run once with the old APK IL to export a real isolated game, then again with
// the new APK IL to exercise its public restore/upgrade path. No player files.
string mode = args[0], apk = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]);
string export = Path.GetFullPath(args[3]);
if (Directory.Exists(output)) throw new IOException("Use a new isolated output");
Directory.CreateDirectory(output);
AssemblyLoadContext.Default.Resolving += (_, name) => {
    string file = Path.Combine(AppContext.BaseDirectory, name.Name + ".dll");
    return File.Exists(file) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(file) : null;
};
using var archive = ZipFile.OpenRead(apk);
byte[] ReadEntry(string name)
{
    using var stream = (archive.GetEntry(name) ?? throw new FileNotFoundException(name)).Open();
    using var bytes = new MemoryStream(); stream.CopyTo(bytes); return bytes.ToArray();
}
string Asset(string name) => "assets/" + (name.StartsWith("client/") ? "www/content/" + name[7..]
    : name.StartsWith("legacy/") ? "data/" + name[7..] : name.StartsWith("frontend/") ? "www/" + name[9..] : name);
Func<string, byte[]> read = name => ReadEntry(Asset(name));
var ctor = typeof(ModBase).GetConstructors().Single();
var parameters = ctor.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
using var baseIndex = JsonDocument.Parse(ReadEntry("assets/runtime-content.json"));
parameters[0] = read; parameters[1] = baseIndex.RootElement.GetProperty("files").EnumerateArray()
    .Select(f => f.GetProperty("path").GetString()!).ToArray();
var baseline = (ModBase)ctor.Invoke(parameters);
using var descriptor = JsonDocument.Parse(ReadEntry("assets/performance-test.json"));
var packaged = new PackagedMod(baseline, ReadEntry("assets/performance-mod/mod.json"),
    name => ReadEntry("assets/performance-mod/" + name), descriptor.RootElement.GetProperty("bytes").GetInt64());
string saves = Path.Combine(output, "saves");
var store = new ModStore(baseline, Path.Combine(output, "mods"), saves, packaged);
JsonNode Call(string route, object body)
{
    var response = JsonNode.Parse(store.Dispatch("/api/" + route, JsonSerializer.Serialize(body)))!;
    if ((bool?)response["ok"] != true) throw new Exception(route + ": " + response);
    return response["data"]!;
}
int checks = 0;
void Check(bool valid, string label) { if (!valid) throw new Exception(label); checks++; }
Call("catalog", new { });
if (mode == "export")
{
    Call("start", new { scenario = "conquest7", country = "c15yn" });
    Call("save", new { slot = 1, mode = 2 });
    using var stream = File.Create(export);
    store.ExportSaves(stream, "0.2.50-perf.9", "android-package-desktop-probe");
    Check(File.Exists(Directory.GetFiles(saves, "slot-1.json", SearchOption.AllDirectories).Single()), "Old package did not create the requested slot");
}
else if (mode == "import")
{
    var method = typeof(ModStore).GetMethod("ImportSaves")!;
    object? Import(bool preview, string importMode = "restore", string? identity = null)
    {
        using var stream = File.OpenRead(export);
        var ps = method.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
        ps[0] = stream; ps[1] = true; ps[2] = importMode; ps[3] = identity; ps[4] = preview;
        return method.Invoke(store, ps);
    }
    var preview = JsonSerializer.SerializeToNode(Import(true))!;
    Check(preview["Problem"] == null && (bool?)preview["Imported"] == false, "Restore preview failed");
    string identity = preview["Groups"]!.AsArray().First(g => (bool?)g!["SameFamily"] == true)!["Identity"]!.GetValue<string>();
    var migration = JsonSerializer.SerializeToNode(Import(true, "current", identity))!;
    File.WriteAllText(Path.Combine(output, "migration-preview.json"), migration.ToJsonString());
    Check(migration["Problem"] == null, "Migration preview failed: " + migration["Problem"]);
    var committed = JsonSerializer.SerializeToNode(Import(false, "current", identity))!;
    Check((bool?)committed["Imported"] == true, "Restore was not committed");
    using var incoming = ZipFile.OpenRead(export);
    foreach (var entry in incoming.Entries.Where(e => e.FullName.StartsWith("saves/")))
    {
        using var input = entry.Open(); using var bytes = new MemoryStream(); input.CopyTo(bytes);
        string suffix = entry.FullName[6..].Replace('/', Path.DirectorySeparatorChar);
        Check(Directory.GetFiles(Path.Combine(saves, "recovery"), Path.GetFileName(suffix), SearchOption.AllDirectories)
            .Any(path => path.EndsWith(suffix, StringComparison.Ordinal) && File.ReadAllBytes(path).SequenceEqual(bytes.ToArray())),
            "Migration did not retain original bytes: " + entry.FullName);
    }
    Call("catalog", new { });
    var slots = Call("saves", new { mode = 2 });
    Check((bool?)slots[1]?["exists"] == true, "Restored legacy slot is missing");
    Call("load", new { slot = 1, mode = 2 });
    Call("save", new { slot = 2, mode = 2 });
    Call("load", new { slot = 2, mode = 2 });
    Check(Directory.GetFiles(saves, "slot-2.json", SearchOption.AllDirectories).Length == 1,
        "Imported game cannot save and reload in the new app");
    JsonObject Facts(byte[] slot)
    {
        var wrapper = JsonNode.Parse(slot)!;
        var encoded = wrapper["session"]!;
        var session = encoded is JsonObject ? encoded : JsonNode.Parse(Convert.FromBase64String(encoded.GetValue<string>()))!;
        var world = session["payload"]!["world"]!["payload"]!;
        var facts = new JsonObject();
        foreach (string key in new[] { "round", "activeFaction", "randomState", "aiRandomState", "extensionState",
            "triggeredScenarioEvents", "scenarioChoices", "scenarioEventProgress" }) facts[key] = world[key]?.DeepClone();
        facts["units"] = new JsonArray(world["units"]!.AsArray().Select(u => (JsonNode)new JsonObject {
            ["id"] = u!["id"]?.DeepClone(), ["owner"] = u["owner"]?.DeepClone(), ["cell"] = u["cell"]?.DeepClone(),
            ["health"] = u["combatant"]?["health"]?.DeepClone(), ["experience"] = u["experience"]?.DeepClone(),
            ["acted"] = u["acted"]?.DeepClone(), ["movement"] = u["remainingMovement"]?.DeepClone() }).ToArray());
        facts["factions"] = new JsonArray(world["factions"]!.AsArray().Select(f => (JsonNode)new JsonObject {
            ["id"] = f!["id"]?.DeepClone(), ["camp"] = f["camp"]?.DeepClone(), ["resources"] = f["resources"]?.DeepClone() }).ToArray());
        return facts;
    }
    var oldSlot = incoming.Entries.Single(e => e.FullName.EndsWith("/slot-1.json"));
    using (var oldStream = oldSlot.Open())
    using (var oldBytes = new MemoryStream())
    {
        oldStream.CopyTo(oldBytes);
        var before = Facts(oldBytes.ToArray());
        var after = Facts(File.ReadAllBytes(Directory.GetFiles(saves, "slot-2.json", SearchOption.AllDirectories).Single()));
        Check(JsonNode.DeepEquals(before, after), "Migration changed game state or either RNG stream");
    }
    using var target = File.Create(Path.Combine(output, "reexport.zip"));
    store.ExportSaves(target, "0.2.54-perf.10", "android-package-desktop-probe");
}
else throw new ArgumentException("export or import required");
var result = new { checks, errors = 0, mode, apkSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(apk))),
    scope = "Actual APK gameplay IL on desktop CLR; isolated old export/new restore and reload; no Android execution" };
File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(result));
Console.WriteLine(JsonSerializer.Serialize(result));
