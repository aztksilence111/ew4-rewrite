using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ew4.Client;
using Ew4.Mods;

string root = Path.GetFullPath(args[0]), run = Path.GetFullPath(args[1]);
if (Directory.Exists(run)) throw new IOException("Use a fresh isolated run directory");
Directory.CreateDirectory(run);
int checks = 0;
void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
ModStore Empty(string name) => new(new ModBase(_ => [], []), Path.Combine(run, name, "mods"), Path.Combine(run, name, "saves"));
string Save(string store, string path) => Path.Combine(run, store, "saves", path);
void Write(string path, byte[] bytes) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, bytes); }
string Hash(string path) { using var input = File.OpenRead(path); return Convert.ToHexStringLower(SHA256.HashData(input)); }
string Bundle(string name, params (string Path, long Bytes, bool Random)[] entries)
{
    string path = Path.Combine(run, name + ".zip");
    using var output = File.Create(path); using var zip = new ZipArchive(output, ZipArchiveMode.Create);
    var manifest = new List<object>(); var rng = new Random(151651);
    byte[] buffer = new byte[65536];
    foreach (var item in entries)
    {
        using var entry = zip.CreateEntry("saves/" + item.Path).Open();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (long offset = 0; offset < item.Bytes; offset += buffer.Length)
        {
            // About 34.25 MiB compressed, but one 70 MiB raw file.
            if (item.Random && offset < 3425L * 1024 * 1024 / 100) rng.NextBytes(buffer);
            else Array.Clear(buffer);
            int count = (int)Math.Min(buffer.Length, item.Bytes - offset);
            entry.Write(buffer, 0, count); hash.AppendData(buffer, 0, count);
        }
        manifest.Add(new { path = "saves/" + item.Path, bytes = item.Bytes, sha256 = Convert.ToHexStringLower(hash.GetHashAndReset()) });
    }
    using (var metadata = zip.CreateEntry("export-info.json").Open())
        JsonSerializer.Serialize(metadata, new { format = "ew4-save-export", version = 1, files = manifest });
    return path;
}
SaveImportResult Import(ModStore store, string path, bool preview = false)
{ using var input = File.OpenRead(path); return store.ImportSaves(input, true, preview: preview); }
void Reject(ModStore store, string path, string message)
{
    try { Import(store, path); }
    catch (InvalidDataException error) { Check(error.Message.Contains(message, StringComparison.Ordinal), error.Message); return; }
    throw new Exception("Expected rejection: " + message);
}

string large = Bundle("34mb-single", ("saves/mode-2/slot-1.json", 70L * 1024 * 1024, true));
var largeStore = Empty("large");
Check(Import(largeStore, large, true).Preview && !File.Exists(Save("large", "saves/mode-2/slot-1.json")), "large preview is read-only");
Check(Import(largeStore, large).Imported, "34 MiB ZIP with >64 MiB file restores");
Check(new FileInfo(Save("large", "saves/mode-2/slot-1.json")).Length == 70L * 1024 * 1024, "large file restored whole");
using (var input = ZipFile.OpenRead(large))
using (var item = input.GetEntry("saves/saves/mode-2/slot-1.json")!.Open())
    Check(Convert.ToHexStringLower(SHA256.HashData(item)) == Hash(Save("large", "saves/mode-2/slot-1.json")), "large raw bytes match");
var six = Enumerable.Range(0, 6).Select(i => ($"saves/mode-2/slot-{i}.json", 50L * 1024 * 1024, false)).ToArray();
string aggregate = Bundle("aggregate-300mb", six);
GC.Collect(); long allocation = GC.GetTotalAllocatedBytes(true);
Check(Import(Empty("aggregate"), aggregate).Imported, ">256 MiB aggregate restores");
allocation = GC.GetTotalAllocatedBytes(true) - allocation;
Check(allocation < 48L * 1024 * 1024, "restore allocates less than raw archive: " + allocation);
Reject(Empty("too-big"), Bundle("too-big", ("slot-1.json", 256L * 1024 * 1024 + 1, false)), "256MiB");
Reject(Empty("too-many-bytes"), Bundle("too-many-bytes", Enumerable.Range(0, 5)
    .Select(i => ($"slot-{i}.json", 210L * 1024 * 1024, false)).ToArray()), "1GiB");

// A late checksum failure must not partially restore an earlier file.
Write(Save("failure", "slot-0.json"), [42]);
string bad = Bundle("bad-hash", ("slot-0.json", 9, false), ("slot-1.json", 9, false));
using (var zip = ZipFile.Open(bad, ZipArchiveMode.Update))
{ zip.GetEntry("saves/slot-1.json")!.Delete(); using var item = zip.CreateEntry("saves/slot-1.json").Open(); item.Write(new byte[] {1,2,3,4,5,6,7,8,9}); }
Reject(Empty("failure"), bad, "校验失败");
Check(File.ReadAllBytes(Save("failure", "slot-0.json")).SequenceEqual(new byte[] {42}), "late bad hash preserves live file");
Check(!File.Exists(Save("failure", "slot-1.json")), "late bad hash creates no live files");

// The second atomic replacement fails after the first has succeeded.
var rollback = Empty("rollback"); Write(Save("rollback", "slot-0.json"), [42]); Write(Save("rollback", "slot-1.json"), [43]);
string rollbackZip = Bundle("rollback", ("slot-0.json", 9, false), ("slot-1.json", 9, false));
using (var locked = new FileStream(Save("rollback", "slot-1.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
{
    bool failed = false; try { Import(rollback, rollbackZip); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { failed = true; }
    Check(failed, "locked target refuses replacement");
}
Check(File.ReadAllBytes(Save("rollback", "slot-0.json")).SequenceEqual(new byte[] {42}), "earlier replacement rolled back");
Check(File.ReadAllBytes(Save("rollback", "slot-1.json")).SequenceEqual(new byte[] {43}), "locked original unchanged");
Check(Directory.GetFiles(Path.Combine(run, "rollback/saves/recovery"), "*.json", SearchOption.AllDirectories).Length == 2, "durable recovery retains originals");

// Exact inner bytes, including whitespace and Chinese text, survive both forms.
byte[] session = Encoding.UTF8.GetBytes("{ \"format\": \"测试\", \"payload\": {\"a\":1} }");
var sample = new ClientSlot("scenario", null, session);
byte[] inline = JsonSerializer.SerializeToUtf8Bytes(sample, ClientGame.Json);
Check(JsonNode.Parse(inline)!["session"] is JsonObject, "new slots inline JSON");
Check(JsonSerializer.Deserialize<ClientSlot>(inline, ClientGame.Json)!.Session.SequenceEqual(session), "inline JSON preserves checksum bytes");
var legacy = JsonNode.Parse(inline)!; legacy["session"] = Convert.ToBase64String(session);
Check(JsonSerializer.Deserialize<ClientSlot>(legacy.ToJsonString(), ClientGame.Json)!.Session.SequenceEqual(session), "legacy Base64 still readable");

checks += SaveExportChecks.Run(root);
checks += SaveImportChecks.Run(root);

// Real full Mod, same APK content as the established performance baseline.
using var apk = ZipFile.OpenRead(Path.GetFullPath(args[2]));
byte[] Entry(string name) { using var input = apk.GetEntry(name)!.Open(); using var bytes = new MemoryStream(); input.CopyTo(bytes); return bytes.ToArray(); }
string Asset(string name) => "assets/" + (name.StartsWith("client/") ? "www/content/" + name[7..]
    : name.StartsWith("legacy/") ? "data/" + name[7..] : name.StartsWith("frontend/") ? "www/" + name[9..] : name);
using var index = JsonDocument.Parse(Entry("assets/runtime-content.json"));
var baseline = new ModBase(name => Entry(Asset(name)), index.RootElement.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("path").GetString()!));
using var descriptor = JsonDocument.Parse(Entry("assets/performance-test.json"));
var packaged = new PackagedMod(baseline, Entry("assets/performance-mod/mod.json"), name => Entry("assets/performance-mod/" + name), descriptor.RootElement.GetProperty("bytes").GetInt64());
var real = new ModStore(baseline, Path.Combine(run, "real/mods"), Path.Combine(run, "real/saves"), packaged);
JsonNode Call(string op, object payload)
{
    var result = JsonNode.Parse(real.Dispatch("/api/" + op, JsonSerializer.Serialize(payload)))!;
    Check((bool?)result["ok"] == true, op + ": " + result); return result["data"]!;
}
Call("start", new { scenario = "conquest7", country = "c15yn" }); Call("save", new { slot = 1, mode = 2 });
string slotPath = Directory.GetFiles(Path.Combine(run, "real/saves"), "slot-1.json", SearchOption.AllDirectories).Single();
byte[] newSlot = File.ReadAllBytes(slotPath);
var decoded = JsonSerializer.Deserialize<ClientSlot>(newSlot, ClientGame.Json)!;
var oldSlot = JsonNode.Parse(newSlot)!; oldSlot["session"] = Convert.ToBase64String(decoded.Session);
byte[] oldBytes = Encoding.UTF8.GetBytes(oldSlot.ToJsonString(ClientGame.Json));
File.WriteAllBytes(slotPath, oldBytes); Call("load", new { slot = 1, mode = 2 }); Call("save", new { slot = 2, mode = 2 }); Call("load", new { slot = 2, mode = 2 });
byte[] reloaded = File.ReadAllBytes(Directory.GetFiles(Path.Combine(run, "real/saves"), "slot-2.json", SearchOption.AllDirectories).Single());
var savedSession = JsonNode.Parse(JsonSerializer.Deserialize<ClientSlot>(reloaded, ClientGame.Json)!.Session)!;
var originalSession = JsonNode.Parse(decoded.Session)!;
foreach (string key in new[] { "world", "playerFaction", "markets", "tavernCandidates", "rosterDeployments", "battleId", "battleResult", "collectedMedals" })
    Check(JsonNode.DeepEquals(originalSession["payload"]![key], savedSession["payload"]![key]), "real save/load state: " + key);
Call("save-manager", new { op = "save", slot = 1 }); Call("save-manager", new { op = "restore", slot = 1 }); Call("load", new { slot = 2, mode = 2 });
long Compressed(byte[] bytes, CompressionLevel level)
{ using var output = new MemoryStream(); using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true)) { using var item = zip.CreateEntry("slot.json", level).Open(); item.Write(bytes); } return output.Length; }
var sizes = new { oldSlotBytes = oldBytes.Length, newSlotBytes = newSlot.Length,
    oldFastZipBytes = Compressed(oldBytes, CompressionLevel.Fastest), oldOptimalZipBytes = Compressed(oldBytes, CompressionLevel.Optimal),
    newFastZipBytes = Compressed(newSlot, CompressionLevel.Fastest), newOptimalZipBytes = Compressed(newSlot, CompressionLevel.Optimal) };
Check(sizes.newSlotBytes < sizes.oldSlotBytes && sizes.newOptimalZipBytes < sizes.oldFastZipBytes, "real Mod disk and export shrink");
string realZip = Path.Combine(run, "real-export.zip"); using (var output = File.Create(realZip)) real.ExportSaves(output, "save-size-regression");
Check(Import(Empty("roundtrip"), realZip).Imported, "real Mod all save and retention files roundtrip");
var resultSummary = new { checks, errors = 0, rawAggregateBytes = six.Sum(p => p.Item2), restoreAllocatedBytes = allocation,
    reproductionZipBytes = new FileInfo(large).Length, realMod = sizes, deviceExecuted = false };
File.WriteAllText(args[3], JsonSerializer.Serialize(resultSummary, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(resultSummary));
