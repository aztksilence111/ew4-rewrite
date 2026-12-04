using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Mods;
using Ew4.Persistence;

string apk = Path.GetFullPath(args[0]), modPath = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]);
string scenario = args[3];
if (Directory.Exists(output)) throw new IOException("Entry output must be a new isolated directory");
Directory.CreateDirectory(output);
using var package = ZipFile.OpenRead(apk);
byte[] Entry(string name)
{
    using var input = (package.GetEntry(name) ?? throw new FileNotFoundException(name)).Open();
    using var buffer = new MemoryStream(); input.CopyTo(buffer); return buffer.ToArray();
}
string Asset(string name) => "assets/" + (name.StartsWith("client/") ? "www/content/" + name[7..]
    : name.StartsWith("legacy/") ? "data/" + name[7..] : name.StartsWith("frontend/") ? "www/" + name[9..] : name);
var manifest = args[1] == "-" ? null : JsonSerializer.Deserialize<ModManifest>(File.ReadAllBytes(Path.Combine(modPath, "mod.json")), ClientGame.Json)!;
byte[] Read(string name) => manifest?.Files.ContainsKey(name) == true
    ? File.ReadAllBytes(Path.Combine(modPath, name)) : Entry(Asset(name));
var timer = Stopwatch.StartNew();
var constructionPhases = new List<object>();
double phaseStart = 0;
string phaseName = "base";
void Progress(string name)
{
    double now = timer.Elapsed.TotalMilliseconds;
    constructionPhases.Add(new { name = phaseName, elapsedMs = now - phaseStart });
    phaseName = name; phaseStart = now;
}
long allocated = GC.GetAllocatedBytesForCurrentThread();
var basis = new ModBase(name => Entry(Asset(name)), []);
var content = basis.Content(Read, manifest?.Scenarios ?? ["conquest1"], reportProgress: Progress);
Progress("complete");
double contentMs = timer.Elapsed.TotalMilliseconds;
string profile = Path.Combine(output, "profile");
var host = new ClientGame(content, profile);
JsonElement Call(string route, object command)
{
    using var json = JsonDocument.Parse(host.Dispatch("/api/" + route, JsonSerializer.Serialize(command, ClientGame.Json)));
    if (!json.RootElement.GetProperty("ok").GetBoolean()) throw new InvalidOperationException(json.RootElement.GetRawText());
    return json.RootElement.GetProperty("data").Clone();
}
var countries = Call("countries", new { scenario }).EnumerateArray().ToArray();
string? country = scenario == "conquest7" ? countries.First(c => c.GetProperty("name").GetString()!.Contains("云南")).GetProperty("id").GetString()
    : scenario == "conquest1" ? "fra" : null;
timer.Restart();
var initial = content.Start(scenario, country, null, null, null, 481960042392081575, 3493881671538411339).Session
    with { BattleId = "entry-fixed-" + scenario };
double scenarioMs = timer.Elapsed.TotalMilliseconds;
timer.Restart();
var slot = new ClientSlot(scenario, country, SessionSave.Encode(initial));
double encodeMs = timer.Elapsed.TotalMilliseconds;
Directory.CreateDirectory(profile);
File.WriteAllBytes(Path.Combine(profile, "slot-6.json"), JsonSerializer.SerializeToUtf8Bytes(slot, ClientGame.Json));
double loadMs;
IReadOnlyDictionary<string, double> loadPhases;
IReadOnlyDictionary<string, long> loadCounts;
using (var metrics = ClientRequestMetrics.Begin())
{
    timer.Restart();
    Call("load", new { slot = 6 });
    loadMs = timer.Elapsed.TotalMilliseconds;
    loadPhases = metrics.Snapshot(); loadCounts = metrics.Counts();
}
long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
var field = typeof(ClientGame).GetField("game", BindingFlags.Instance | BindingFlags.NonPublic)!;
var final = ((LegacyScenarioStart)field.GetValue(host)!).Session;
var result = new { errors = 0, scenario, country, contentMs, scenarioMs, encodeMs, loadMs, allocatedBytes,
    worldHash = Convert.ToHexStringLower(SHA256.HashData(WorldSave.Encode(final.World))),
    sessionHash = Convert.ToHexStringLower(SHA256.HashData(SessionSave.Encode(final))),
    final.World.RandomState, final.World.AiRandomState, cells = final.World.Cells.Count,
    units = final.World.Units.Count, events = final.World.ScenarioEvents.Count,
    preparedContent = final.World.ScenarioEvents.GetType().Name == "ScenarioEventCatalog", constructionPhases, loadPhases, loadCounts };
File.WriteAllText(Path.Combine(output, "entry.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(result));
