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
Directory.CreateDirectory(output);
using var package = ZipFile.OpenRead(apk);
using var mod = ZipFile.OpenRead(modPath);
var manifest = JsonSerializer.Deserialize<ModManifest>(ReadEntry(mod, "mod.json"), ClientGame.Json)!;
byte[] ReadEntry(ZipArchive zip, string name)
{
    using var input = (zip.GetEntry(name) ?? throw new FileNotFoundException(name)).Open();
    using var buffer = new MemoryStream(); input.CopyTo(buffer); return buffer.ToArray();
}
string Asset(string name) => "assets/" + (name.StartsWith("client/") ? "www/content/" + name[7..]
    : name.StartsWith("legacy/") ? "data/" + name[7..] : name.StartsWith("frontend/") ? "www/" + name[9..] : name);
byte[] Read(string name) => manifest.Files.ContainsKey(name) ? ReadEntry(mod, name) : ReadEntry(package, Asset(name));
var baseline = new ModBase(name => ReadEntry(package, Asset(name)), []);
var content = baseline.Content(Read, manifest.Scenarios);
var field = typeof(ClientGame).GetField("game", BindingFlags.Instance | BindingFlags.NonPublic)!;
GameSession Session(ClientGame host) => ((LegacyScenarioStart)field.GetValue(host)!).Session;
JsonElement Call(ClientGame host, string route, object command)
{
    using var result = JsonDocument.Parse(host.Dispatch("/api/" + route, JsonSerializer.Serialize(command, ClientGame.Json)));
    if (!result.RootElement.GetProperty("ok").GetBoolean()) throw new Exception(result.RootElement.GetRawText());
    return result.RootElement.GetProperty("data").Clone();
}
string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
var selector = new ClientGame(content, Path.Combine(output, "selector"));
var countries = Call(selector, "countries", new { scenario = "conquest7" }).EnumerateArray().ToArray();
string country = countries.First(c => c.GetProperty("name").GetString()!.Contains("云南")).GetProperty("id").GetString()!;
var initial = content.Start("conquest7", country).Session;
initial = initial with { BattleId = "lua-turn-fixed", World = initial.World with { RandomState = 481960042392081575, AiRandomState = 3493881671538411339 } };
var slot = Environment.GetEnvironmentVariable("EW4_TURN_START_SLOT") is { } fixedSlot
    ? JsonSerializer.Deserialize<ClientSlot>(File.ReadAllBytes(fixedSlot), ClientGame.Json)!
    : new ClientSlot("conquest7", country, SessionSave.Encode(initial));
var rows = new List<object>();
foreach (string mode in new[] { "batch", "ordinary" })
{
    string folder = Path.Combine(output, mode); Directory.CreateDirectory(folder);
    File.WriteAllBytes(Path.Combine(folder, "slot-6.json"), JsonSerializer.SerializeToUtf8Bytes(slot, ClientGame.Json));
    var host = new ClientGame(content, folder);
    Call(host, "load", new { slot = 6 });
    // Dismiss only mandatory dialogue, preserving every rule transition.
    for (int i = 0; Session(host).World.PendingDialogue != null && i < 100; i++)
        Call(host, "action", new { op = "dialogue", revision = Session(host).Revision });
    var before = Session(host).World;
    int calls = 0, steps = 0;
    double maxRequestMs = 0;
    using var sequence = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    var timer = Stopwatch.StartNew();
    void Request(string op)
    {
        var clock = Stopwatch.StartNew();
        var response = Call(host, "action", new { op, revision = Session(host).Revision, compact = true, delta = true });
        maxRequestMs = Math.Max(maxRequestMs, clock.Elapsed.TotalMilliseconds); calls++;
        steps += response.TryGetProperty("steps", out var count) ? count.GetInt32() : 1;
        if (mode == "ordinary") sequence.AppendData(WorldSave.Encode(Session(host).World));
    }
    Request("end");
    while (calls < 1000)
    {
        var world = Session(host).World;
        if (world.PendingDialogue != null || world.PendingOrderAction != null || world.Phase == TurnPhase.Finished
            || world.Factions.Single(f => f.Id == world.ActiveFaction).Human) break;
        Request(mode == "batch" ? "ai_batch" : "ai");
    }
    timer.Stop();
    var final = Session(host).World;
    File.WriteAllBytes(Path.Combine(folder, "final-world.json"), WorldSave.Encode(final));
    rows.Add(new { mode, elapsedMs = timer.Elapsed.TotalMilliseconds, calls, steps, maxRequestMs,
        round = final.Round, final.ActiveFaction, final.RandomState, final.AiRandomState,
        beforeSha256 = Hash(WorldSave.Encode(before)), finalSha256 = Hash(WorldSave.Encode(final)),
        sequenceSha256 = mode == "ordinary" ? Convert.ToHexStringLower(sequence.GetHashAndReset()) : null });
    Console.WriteLine(JsonSerializer.Serialize(rows[^1]));
}
var result = new { errors = 0, country, runtimeHasCompiledChunks = typeof(ExtensionScriptRuntime).GetField("chunks", BindingFlags.Instance | BindingFlags.NonPublic) != null, rows };
File.WriteAllText(Path.Combine(output, "results.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(result));
