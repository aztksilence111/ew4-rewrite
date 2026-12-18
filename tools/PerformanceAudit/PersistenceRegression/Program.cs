using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ew4.Client;
using Ew4.Core;
using Ew4.Mods;
using Ew4.Persistence;

string apk = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[2]);
string? Option(string name) => Array.IndexOf(args, name) is int i && i >= 0 ? args[i + 1] : null;
string scenario = Option("--scenario") ?? "conquest7";
bool original = args[1] == "-", checksOnly = args.Contains("--checks"), diagnoseLoad = args.Contains("--diagnose-load");
bool loadOnly = args.Contains("--load-only");
if (Directory.Exists(output)) throw new IOException("Output must be a new isolated directory");
Directory.CreateDirectory(output);
using var package = ZipFile.OpenRead(apk);
using var mod = original ? null : ZipFile.OpenRead(Path.GetFullPath(args[1]));
byte[] Entry(ZipArchive zip, string name)
{
    using var input = (zip.GetEntry(name) ?? throw new FileNotFoundException(name)).Open();
    using var bytes = new MemoryStream(); input.CopyTo(bytes); return bytes.ToArray();
}
string Asset(string name) => "assets/" + (name.StartsWith("client/") ? "www/content/" + name[7..]
    : name.StartsWith("legacy/") ? "data/" + name[7..] : name.StartsWith("frontend/") ? "www/" + name[9..] : name);
var manifest = original ? null : JsonSerializer.Deserialize<ModManifest>(Entry(mod!, "mod.json"), ClientGame.Json)!;
var contentReads = new SortedDictionary<string, string>(StringComparer.Ordinal);
string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
byte[] Read(string name)
{
    byte[] bytes = manifest?.Files.ContainsKey(name) == true ? Entry(mod!, name) : Entry(package, Asset(name));
    contentReads[name] = Hash(bytes); return bytes;
}
var baseline = new ModBase(name => Entry(package, Asset(name)), []);
var content = baseline.Content(Read, manifest?.Scenarios ?? [scenario]);
string? country = Option("--country") ?? (scenario == "conquest7" ? "yn" : null);
if (scenario == "conquest7")
{
    var choosing = new ClientGame(content, Path.Combine(output, "choosing"));
    using var countries = JsonDocument.Parse(choosing.Dispatch("/api/countries", JsonSerializer.Serialize(new { scenario })));
    country = countries.RootElement.GetProperty("data").EnumerateArray().First(c => c.GetProperty("name").GetString()!.Contains("云南"))
        .GetProperty("id").GetString();
}
var state = content.Start(scenario, country, null, null, null, 481960042392081575, 3493881671538411339).Session
    with { BattleId = "persistence-fixed-" + scenario };
var binding = new SessionContentBinding(state.ContentRevision, state.World.ContentRevision, state.Account.ContentRevision);
var schema = (JsonSerializerOptions)typeof(WorldSave).GetField("Options", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

// Independent old encoder: share the format schema, never the production writer.
byte[] Envelope(string format, int version, byte[] payload)
{
    using var stream = new MemoryStream();
    using (var writer = new Utf8JsonWriter(stream))
    {
        writer.WriteStartObject(); writer.WriteString("format", format); writer.WriteNumber("version", version);
        writer.WriteString("sha256", Hash(payload)); writer.WritePropertyName("payload");
        writer.WriteRawValue(payload, true); writer.WriteEndObject();
    }
    return stream.ToArray();
}
byte[] OldWorld() => Envelope("ew4.rewrite.save", WorldSave.Version, JsonSerializer.SerializeToUtf8Bytes(state.World, schema));
byte[] OldSession()
{
    using var stream = new MemoryStream();
    using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = schema.Encoder }))
    {
        writer.WriteStartObject(); writer.WriteString("contentRevision", state.ContentRevision);
        writer.WriteNumber("revision", state.Revision); writer.WriteString("playerFaction", state.PlayerFaction);
        writer.WritePropertyName("world"); writer.WriteRawValue(OldWorld(), true);
        void Property<T>(string name, T value) { writer.WritePropertyName(name); JsonSerializer.Serialize(writer, value, schema); }
        Property("account", state.Account); Property("markets", state.Markets); Property("tavernCandidates", state.TavernCandidates);
        Property("rosterDeployments", state.RosterDeployments); writer.WriteString("battleId", state.BattleId);
        Property("battleResult", state.BattleResult); writer.WriteNumber("collectedMedals", state.CollectedMedals); writer.WriteEndObject();
    }
    return Envelope("ew4.rewrite.session", SessionSave.Version, stream.ToArray());
}
byte[] encoded = OldSession(), worldBytes = OldWorld();
var rows = new List<object>();
using var process = Process.GetCurrentProcess();
var loadPhases = new List<object>();
string? loadedSessionHash = null, loadedWorldHash = null;
var outcomes = new SortedDictionary<string, string>(StringComparer.Ordinal);
void Check(bool value, string message) { if (!value) throw new Exception(message); }
void Sample(string stage, Action action, int count)
{
    for (int i = 0; i < count; i++)
    {
        var cpu = process.TotalProcessorTime;
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        long bytes = GC.GetAllocatedBytesForCurrentThread(); var timer = Stopwatch.StartNew();
        action(); timer.Stop(); bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        rows.Add(new { stage, sample = i, ms = timer.Elapsed.TotalMilliseconds, allocatedBytes = bytes,
            cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds,
            gen0 = GC.CollectionCount(0) - gen0, gen1 = GC.CollectionCount(1) - gen1, gen2 = GC.CollectionCount(2) - gen2 });
    }
}
if (checksOnly)
{
    Check(encoded.AsSpan().SequenceEqual(SessionSave.Encode(state)), "Session encoder bytes changed");
    Check(worldBytes.AsSpan().SequenceEqual(WorldSave.Encode(state.World)), "World encoder bytes changed");
    Check(Enumerable.Range(0, 8).AsParallel().All(_ => encoded.AsSpan().SequenceEqual(SessionSave.Encode(state))), "Concurrent encoding shares buffers");
    void Probe(string name, byte[] bytes, bool world = false, SaveReadLimits? limits = null)
    {
        try { outcomes[name] = world ? Hash(WorldSave.Encode(WorldSave.Decode(bytes, binding.World, limits)))
            : Hash(SessionSave.Encode(SessionSave.Decode(bytes, binding, limits))); }
        catch (RuleViolation error) { outcomes[name] = error.Code; }
    }
    byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
    string worldJson = Encoding.UTF8.GetString(worldBytes), sessionJson = Encoding.UTF8.GetString(encoded);
    void Rehashed(string name, Action<JsonObject> mutate)
    {
        var root = JsonNode.Parse(encoded)!.AsObject(); mutate(root);
        Probe(name, Envelope("ew4.rewrite.session", SessionSave.Version, Bytes(root["payload"]!.ToJsonString())));
    }
    Probe("canonical", encoded); Probe("world-canonical", worldBytes, true);
    int propertyOffset = sessionJson.IndexOf("\"payload\":", StringComparison.Ordinal);
    Probe("escaped-property", Bytes(sessionJson[..propertyOffset] + "\"paylo\\u0061d\":" + sessionJson[(propertyOffset + 10)..]));
    using var sessionDocument = JsonDocument.Parse(encoded);
    string sessionPayload = sessionDocument.RootElement.GetProperty("payload").GetRawText();
    Probe("reordered-envelope", Bytes("{\"payload\":" + sessionPayload + ",\"sha256\":\""
        + sessionDocument.RootElement.GetProperty("sha256").GetString() + "\",\"version\":2,\"format\":\"ew4.rewrite.session\"}"));
    var pretty = new JsonSerializerOptions { WriteIndented = true, Encoder = schema.Encoder };
    byte[] prettyWorld = Envelope("ew4.rewrite.save", WorldSave.Version, Bytes(JsonNode.Parse(worldBytes)!["payload"]!.ToJsonString(pretty)));
    Probe("world-whitespace", prettyWorld, true);
    string spacedPayload = "{\n" + sessionPayload[1..^1].Replace(worldJson, Encoding.UTF8.GetString(prettyWorld)) + "\n}";
    Probe("session-whitespace", Envelope("ew4.rewrite.session", SessionSave.Version, Bytes(spacedPayload)));
    Probe("truncated", encoded[..^4]); Probe("size", encoded, limits: new(20)); Probe("depth", encoded, limits: new(MaximumDepth: 4));
    Probe("trailing-value", encoded.Concat("{}"u8.ToArray()).ToArray());
    Probe("trailing-garbage", encoded.Concat("x"u8.ToArray()).ToArray());
    Probe("trailing-whitespace", encoded.Concat(" \r\n\t"u8.ToArray()).ToArray());
    Probe("duplicate-root", Bytes(sessionJson.Replace("\"version\":2,", "\"version\":2,\"version\":2,")));
    Probe("duplicate-nested", Bytes(sessionJson.Replace("\"aiRandomState\":", "\"aiRandomState\":1,\"aiRandomState\":")));
    Probe("checksum", Bytes(sessionJson.Replace("persistence-fixed-", "changed-fixed-")));
    Rehashed("missing-required", root => root["payload"]!.AsObject().Remove("markets"));
    Rehashed("unknown-field", root => root["payload"]!["unknownField"] = 1);
    Rehashed("wrong-binding", root => root["payload"]!["contentRevision"] = "incorrect");
    Rehashed("null-world", root => root["payload"]!["world"] = null);
    Rehashed("inner-checksum", root => root["payload"]!["world"]!["sha256"] = new string('0', 64));
    Rehashed("inner-version", root => root["payload"]!["world"]!["version"] = 99);
    Rehashed("inner-unknown-field", root => {
        root["payload"]!["world"]!["payload"]!["unknownField"] = 1;
        root["payload"]!["world"]!["sha256"] = Hash(Bytes(root["payload"]!["world"]!["payload"]!.ToJsonString()));
    });
    foreach (int version in new[] { 4, 5, 6, 7, 8 })
        Probe("world-version-" + version, Bytes(worldJson.Replace("\"version\":" + WorldSave.Version, "\"version\":" + version)), true);
    // Bad UTF8 must not become a new accepted wire format after removing transcoding.
    byte[] invalid = encoded.ToArray(); int offset = sessionJson.IndexOf("persistence-fixed-", StringComparison.Ordinal);
    offset = Encoding.UTF8.GetByteCount(sessionJson.AsSpan(0, offset)); invalid[offset] = 0xff;
    Probe("invalid-utf8", invalid);
    foreach (string name in new[] { "canonical", "escaped-property", "reordered-envelope", "session-whitespace", "trailing-whitespace" })
        Check(outcomes[name] == Hash(encoded), "Valid noncanonical session was rejected: " + name);
    Check(outcomes["world-whitespace"] == Hash(worldBytes), "Valid world whitespace was rejected");
    string atomic = Path.Combine(output, "atomic-session.json");
    SessionSave.WriteAtomic(atomic, state); SessionSave.WriteAtomic(atomic, state with { Revision = state.Revision + 1 });
    Check(SessionSave.Read(atomic, binding).Revision == state.Revision + 1 && File.ReadAllBytes(atomic + ".bak").AsSpan().SequenceEqual(encoded), "Atomic backup differs");
    try { SessionSave.WriteAtomic(atomic, state with { Revision = -1 }); throw new Exception("Invalid save accepted"); } catch (RuleViolation) { }
    Check(SessionSave.Read(atomic, binding).Revision == state.Revision + 1 && Directory.GetFiles(output, "*.tmp").Length == 0, "Failed save damaged commit");
    using var metrics = RuleMetrics.Begin();
    _ = SessionSave.Encode(state); _ = SessionSave.Decode(encoded, binding);
    File.WriteAllText(Path.Combine(output, "metrics.json"), JsonSerializer.Serialize(new { counts = metrics.Counts(), phases = metrics.Snapshot() }));
}
else
{
    if (!diagnoseLoad && !loadOnly)
    {
        Sample("encode", () => { _ = SessionSave.Encode(state); }, 4);
        Sample("decode", () => { _ = SessionSave.Decode(encoded, binding); }, 4);
        string target = Path.Combine(output, "atomic-session.json");
        Sample("atomic", () => SessionSave.WriteAtomic(target, state), 4);
    }
    string profile = Path.Combine(output, "profile"); Directory.CreateDirectory(profile);
    File.WriteAllBytes(Path.Combine(profile, "slot-6.json"), JsonSerializer.SerializeToUtf8Bytes(new ClientSlot(scenario, country, encoded), ClientGame.Json));
    var host = new ClientGame(content, profile);
    Sample("client-load", () => {
        using var metrics = diagnoseLoad ? ClientRequestMetrics.Begin() : null;
        using var result = JsonDocument.Parse(host.Dispatch("/api/load", "{\"slot\":6}"));
        Check(result.RootElement.GetProperty("ok").GetBoolean(), "Client load failed: " + result.RootElement.GetRawText());
        if (metrics != null) loadPhases.Add(new { phasesMsNestedDoNotAdd = metrics.Snapshot(), counts = metrics.Counts() });
    }, 4);
    var loaded = ((Ew4.Legacy.LegacyScenarioStart)typeof(ClientGame).GetField("game", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(host)!).Session;
    loadedSessionHash = Hash(SessionSave.Encode(loaded)); loadedWorldHash = Hash(WorldSave.Encode(loaded.World));
}
File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(new {
    errors = 0, scenario, country, encodedBytes = encoded.Length, sessionHash = Hash(encoded), worldHash = Hash(worldBytes),
    roundtripHash = Hash(SessionSave.Encode(SessionSave.Decode(encoded, binding))),
    loadedSessionHash, loadedWorldHash, outcomes, rows, loadPhases, contentReads, platform = "Windows .NET; not Android execution", setupExcluded = true,
    firstSampleSeparate = true, diagnosticsSeparate = checksOnly || diagnoseLoad, loadOnly
}));
Console.WriteLine(JsonSerializer.Serialize(new { errors = 0, scenario, checks = outcomes.Count, samples = rows.Count, encodedBytes = encoded.Length }));
