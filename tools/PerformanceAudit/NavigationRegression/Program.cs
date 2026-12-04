using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Mods;
using Ew4.Persistence;

// Use a caller-owned isolated profile. Reads the actual package without extracting assets.
string apk = Path.GetFullPath(args[0]), modPath = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]);
string? Option(string name) => Array.IndexOf(args, name) is int i && i >= 0 ? args[i + 1] : null;
var storyChoices = Option("--story-choices") is { } choiceFile
    ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(choiceFile))! : new();
string scenario = Option("--scenario") ?? "conquest7";
int rounds = int.Parse(Option("--rounds") ?? "1");
int playerAttacks = int.Parse(Option("--player-attacks") ?? "0");
if (playerAttacks < 0 || playerAttacks > 32) throw new ArgumentException("player-attacks must be 0..32");
if (rounds < 1 || rounds > 20) throw new ArgumentException("rounds must be 1..20");
bool original = args[1] == "-", trace = !args.Contains("--no-trace");
if (Directory.Exists(output)) throw new IOException("Output must be a new isolated directory");
Directory.CreateDirectory(output);
using var package = ZipFile.OpenRead(apk);
using var mod = original || Directory.Exists(modPath) ? null : ZipFile.OpenRead(modPath);
byte[] ReadEntry(ZipArchive zip, string name)
{
    using var input = (zip.GetEntry(name) ?? throw new FileNotFoundException(name)).Open();
    using var buffer = new MemoryStream(); input.CopyTo(buffer); return buffer.ToArray();
}
string Asset(string name) => "assets/" + (name.StartsWith("client/") ? "www/content/" + name[7..]
    : name.StartsWith("legacy/") ? "data/" + name[7..] : name.StartsWith("frontend/") ? "www/" + name[9..] : name);
byte[] ReadMod(string name)
{
    if (mod != null) return ReadEntry(mod, name);
    string path = Path.GetFullPath(Path.Combine(modPath, name));
    if (!path.StartsWith(modPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        throw new IOException("Mod resource escaped its directory");
    return File.ReadAllBytes(path);
}
var manifest = original ? null : JsonSerializer.Deserialize<ModManifest>(ReadMod("mod.json"), ClientGame.Json)!;
var contentReads = new SortedDictionary<string, string>(StringComparer.Ordinal);
byte[] Read(string name)
{
    byte[] bytes = manifest?.Files.ContainsKey(name) == true ? ReadMod(name) : ReadEntry(package, Asset(name));
    contentReads[name] = Convert.ToHexStringLower(SHA256.HashData(bytes));
    return bytes;
}
var baseline = new ModBase(name => ReadEntry(package, Asset(name)), []);
var content = baseline.Content(Read, manifest?.Scenarios ?? ["conquest1"]);
var host = new ClientGame(content, Path.Combine(output, "profile"));
string? presentedViewToken = null;
string? lastResponse = null;
JsonElement Call(string route, object command)
{
    lastResponse = host.Dispatch("/api/" + route, JsonSerializer.Serialize(command, ClientGame.Json));
    using var json = JsonDocument.Parse(lastResponse);
    if (!json.RootElement.GetProperty("ok").GetBoolean()) throw new Exception(json.RootElement.GetRawText());
    if (json.RootElement.TryGetProperty("viewToken", out var token) && token.ValueKind == JsonValueKind.String)
        presentedViewToken = token.GetString();
    return json.RootElement.GetProperty("data").Clone();
}
var countries = Call("countries", new { scenario }).EnumerateArray().ToArray();
string? country = Option("--country") ?? (scenario == "conquest7"
    ? countries.First(c => c.GetProperty("name").GetString()!.Contains("云南")) : countries[0]).GetProperty("id").GetString()!;
if (content.Scenarios.Single(s => s.Id == scenario).Mode != 2) country = null;
var initial = content.Start(scenario, country, null, null, null, 481960042392081575, 3493881671538411339).Session
    with { BattleId = "platform-fixed-" + scenario };
int contentScale = int.Parse(Option("--content-scale") ?? "1");
if (contentScale is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(contentScale));
if (contentScale > 1)
{
    var sourceEvents = initial.World.ScenarioEvents;
    var template = sourceEvents.SelectMany(ScenarioRules.Effects).First(e => e.Type == "unit_spawn" && e.UnitTemplate != null);
    var extra = Enumerable.Range(0, checked(sourceEvents.Count * (contentScale - 1))).Select(i => new ScriptedScenarioEvent {
        Id = "scale.event." + i, Condition = new() { Type = "round", Compare = "ge", Value = 999999 },
        Effects = new[] { template with { Unit = "scale.unit." + i, Commander = null, CommanderTemplate = null, CommanderDefinition = null } }
    });
    initial = initial with { World = initial.World with { ScenarioEvents = sourceEvents.Concat(extra).ToArray() } };
}
var slot = new ClientSlot(scenario, country, SessionSave.Encode(initial));
string profile = Path.Combine(output, "profile"); Directory.CreateDirectory(profile);
File.WriteAllBytes(Path.Combine(profile, "slot-6.json"), JsonSerializer.SerializeToUtf8Bytes(slot, ClientGame.Json));
Call("load", new { slot = 6 });
var field = typeof(ClientGame).GetField("game", BindingFlags.NonPublic | BindingFlags.Instance)!;
GameSession Session() => ((Ew4.Legacy.LegacyScenarioStart)field.GetValue(host)!).Session;
void AcknowledgeDialogues(Action<string, string?, string?, string?> send)
{
    for (int i = 0; Session().World.PendingDialogue != null; i++)
    {
        if (i == 1000) throw new Exception("Dialogue acknowledgement exceeded fixture limit");
        var currentStory = StoryPlayback.Current(Session().World);
        if (currentStory != null)
        {
            var step = StoryPlayback.Step(Session().World.Story!, currentStory);
            if (step.Choices.Count != 0)
            {
                string key = currentStory.Scene + "/" + step.Id;
                if (!storyChoices.TryGetValue(key, out var choice) || !step.Choices.Any(c => c.Id == choice))
                {
                    File.WriteAllText(Path.Combine(output, "story-choice-required.json"), JsonSerializer.Serialize(new {
                        key, currentStory.Scene, step.Id, step.Text, step.Choices }, new JsonSerializerOptions { WriteIndented = true }));
                    throw new Exception("Story choice requires an explicit fixture: " + key);
                }
                send("story_choice", currentStory.Id, step.Id, choice);
            }
            else send("story_next", currentStory.Id, step.Id, null);
        }
        else if (ScenarioRules.Pending(Session().World) is { } pending)
        {
            string key = "event/" + pending.Id;
            if (!storyChoices.TryGetValue(key, out var choice) || !pending.Popup!.Choices.Any(c => c.Id == choice))
            {
                File.WriteAllText(Path.Combine(output, "event-choice-required.json"), JsonSerializer.Serialize(new {
                    key, pending.Id, pending.Popup }, new JsonSerializerOptions { WriteIndented = true }));
                throw new Exception("Event choice requires an explicit fixture: " + key);
            }
            send("event_choice", pending.Id, null, choice);
        }
        else send("dialogue", null, null, null);
    }
}
AcknowledgeDialogues((op, offer, tag, target) => { Call("action", new { op, offer, tag, target, revision = Session().Revision, compact = true, delta = true, viewToken = presentedViewToken }); });
if (args.Contains("--auto-battle") && !args.Contains("--unplanned-auto"))
{
    var selectedUnits = Session().World.Units.Where(u => u.Owner == Session().PlayerFaction).Take(2).ToArray();
    if (selectedUnits.Length < 2) throw new Exception("Automatic fixture requires two player units");
    for (int index = 0; index < selectedUnits.Length; index++)
    {
        var unit = selectedUnits[index];
        if (index > 0)
        {
            Call("action", new { op = "player_ai_config", offer = "task_add", revision = Session().Revision });
            Call("action", new { op = "player_ai_config", offer = "mission", kind = "defend", revision = Session().Revision });
        }
        Call("action", new { op = "player_ai_config", offer = "policy", policy = index == 0 ? "aggressive" : "hold", revision = Session().Revision });
        Call("action", new { op = "player_ai_config", offer = "units", units = new[] { unit.Id }, revision = Session().Revision });
        Call("action", new { op = "player_ai_config", offer = "goal", goals = new[] { unit.Cell }, revision = Session().Revision });
        Call("action", new { op = "player_ai_start", revision = Session().Revision });
    }
}
var world = Session().World;
long revision = Session().Revision;
string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
string beforeHash = Hash(WorldSave.Encode(world));
if (!args.Contains("--turn-only")) Call("unit-navigation", new { revision });
var samples = new List<object>();
string[]? ids = null;
for (int i = 0; !args.Contains("--turn-only") && i < 5; i++)
{
    long allocated = GC.GetAllocatedBytesForCurrentThread(); var timer = Stopwatch.StartNew();
    var response = Call("unit-navigation", new { revision }); timer.Stop();
    long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
    string[] next = response.GetProperty("units").EnumerateArray().Select(x => x.GetString()!).ToArray();
    if (ids != null && !ids.SequenceEqual(next)) throw new Exception("Navigation changed between read-only queries");
    ids = next; samples.Add(new { elapsedMs = timer.Elapsed.TotalMilliseconds, allocatedBytes = bytes });
}
using var metrics = ClientRequestMetrics.Begin();
if (!args.Contains("--turn-only")) Call("unit-navigation", new { revision });
string afterHash = Hash(WorldSave.Encode(Session().World));
if (beforeHash != afterHash) throw new Exception("Read-only query mutated world/RNG");
var result = new { errors = 0, country, layersEnabled = WorldUnitLayers.Enabled(world), world.Cells.Count,
    unitCount = world.Units.Count, playerUnits = world.Units.Count(u => u.Owner == Session().PlayerFaction),
    beforeHash, afterHash, ids, samples, phases = metrics.Snapshot(), counts = metrics.Counts() };
File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(new { errors = 0, layersEnabled = WorldUnitLayers.Enabled(world), samples, ids = ids?.Length, beforeHash }));
metrics.Dispose();
if (args.Contains("--moves"))
{
    var moves = new List<object>();
    for (int i = 0; i < 9; i++)
    {
        UnitState? mover = null; int destination = -1;
        foreach (var unit in Session().World.Units.Where(u => u.Owner == Session().PlayerFaction && u.RemainingMovement > 0))
        {
            var selected = Call("action", new { op = "select", cell = unit.Cell, unit = unit.Id, revision = Session().Revision });
            destination = selected.GetProperty("range").EnumerateArray().Select(c => c.GetInt32())
                .Where(c => c != unit.Cell && !Session().World.Units.Any(u => u.Cell == c)).Order().DefaultIfEmpty(-1).First();
            if (destination >= 0) { mover = unit; break; }
        }
        if (mover == null) throw new Exception("No legal movement fixture");
        using var requestMetrics = ClientRequestMetrics.Begin();
        long allocated = GC.GetAllocatedBytesForCurrentThread(); var timer = Stopwatch.StartNew();
        Call("action", new { op = "move", unit = mover.Id, cell = destination, revision = Session().Revision, compact = true, delta = true });
        timer.Stop(); long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        var phases = requestMetrics.Snapshot(); var counts = requestMetrics.Counts(); requestMetrics.Dispose();
        moves.Add(new { index = i, unit = mover.Id, from = mover.Cell, destination, elapsedMs = timer.Elapsed.TotalMilliseconds,
            allocatedBytes = bytes, phases, counts, worldHash = Hash(WorldSave.Encode(Session().World)),
            sessionHash = Hash(SessionSave.Encode(Session())) });
    }
    File.WriteAllText(Path.Combine(output, "moves.json"), JsonSerializer.Serialize(new { moves }, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine(JsonSerializer.Serialize(new { moves = moves.Count, errors = 0 }));
}
if (args.Contains("--turn"))
{
    using var allocationListener = args.Contains("--allocation-profile") ? new AllocationTypeListener() : null;
    using var sequence = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    int calls = 0; double dispatchMs = 0, cpuMs = 0; long allocatedBytes = 0;
    using var cpuProcess = Process.GetCurrentProcess();
    var requestGcCollections = new int[3];
    var turnPhases = new Dictionary<string, double>();
    var turnCounts = new Dictionary<string, long>();
    var committed = new List<object>();
    var requestsMs = new List<double>();
    var roundResults = new List<object>();
    var attackResults = new List<object>();
    var requestProfile = new List<object>();
    long responseBytes = 0, responseMaxBytes = 0;
    var deadline = Stopwatch.StartNew();
    var start = (Ew4.Legacy.LegacyScenarioStart)field.GetValue(host)!;
    var bus = start.Rules.Ai.Movement.Extensions;
    void Advance(string op, string? offer = null, string? tag = null, string? unit = null, string? target = null)
    {
        using var requestMetrics = args.Contains("--metrics") ? ClientRequestMetrics.Begin() : null;
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        var cpuBefore = cpuProcess.TotalProcessorTime;
        long allocated = GC.GetAllocatedBytesForCurrentThread(); var timer = Stopwatch.StartNew();
        Call("action", new { op, offer, tag, unit, target, revision = Session().Revision, compact = true, delta = true, viewToken = presentedViewToken });
        timer.Stop(); dispatchMs += timer.Elapsed.TotalMilliseconds;
        cpuMs += (cpuProcess.TotalProcessorTime - cpuBefore).TotalMilliseconds;
        requestGcCollections[0] += GC.CollectionCount(0) - gen0;
        requestGcCollections[1] += GC.CollectionCount(1) - gen1;
        requestGcCollections[2] += GC.CollectionCount(2) - gen2;
        requestsMs.Add(timer.Elapsed.TotalMilliseconds);
        allocatedBytes += GC.GetAllocatedBytesForCurrentThread() - allocated; calls++;
        if (args.Contains("--request-profile"))
            requestProfile.Add(new { call = calls, op, round = Session().World.Round, faction = Session().World.ActiveFaction,
                elapsedMs = timer.Elapsed.TotalMilliseconds, allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated,
                phasesMsNestedDoNotAdd = requestMetrics?.Snapshot(), counts = requestMetrics?.Counts() });
        if (op == "attack") attackResults.Add(new { round = Session().World.Round, unit, target,
            elapsedMs = timer.Elapsed.TotalMilliseconds, allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated,
            phasesMsNestedDoNotAdd = requestMetrics?.Snapshot(), counts = requestMetrics?.Counts(),
            worldHash = Hash(WorldSave.Encode(Session().World)), sessionHash = Hash(SessionSave.Encode(Session())) });
        // Count actual transport bytes outside request timing and allocation sampling.
        long size = System.Text.Encoding.UTF8.GetByteCount(lastResponse!);
        responseBytes += size; responseMaxBytes = Math.Max(responseMaxBytes, size); lastResponse = null;
        if (requestMetrics != null)
        {
            foreach (var pair in requestMetrics.Snapshot())
                turnPhases[pair.Key] = pair.Key.EndsWith(".max") ? Math.Max(turnPhases.GetValueOrDefault(pair.Key), pair.Value)
                    : turnPhases.GetValueOrDefault(pair.Key) + pair.Value;
            foreach (var pair in requestMetrics.Counts()) turnCounts[pair.Key] = turnCounts.GetValueOrDefault(pair.Key) + pair.Value;
        }
        // Hash outside request timing; compare every committed world, including both RNGs.
        if (trace)
        {
            byte[] saved = WorldSave.Encode(Session().World);
            sequence.AppendData(saved);
            committed.Add(new { call = calls, op, Session().World.Revision, Session().World.ActiveFaction,
                Session().World.Round, hash = Hash(saved), sessionHash = Hash(SessionSave.Encode(Session())) });
        }
        if (deadline.Elapsed > TimeSpan.FromHours(6)) throw new TimeoutException("Six-hour audit limit");
    }
    for (int roundIndex = 0; roundIndex < rounds; roundIndex++)
    {
        if (args.Contains("--ack-dialogues")) AcknowledgeDialogues((op, offer, tag, target) => Advance(op, offer, tag, target: target));
        for (int attackIndex = 0; attackIndex < playerAttacks; attackIndex++)
        {
            var current = (Ew4.Legacy.LegacyScenarioStart)field.GetValue(host)!;
            var next = current.Session.World;
            if (next.PendingDialogue != null || next.PendingOrderAction != null || next.Phase != TurnPhase.Active) break;
            AiCandidate<AiStrikeCommand>? choice = null;
            foreach (var actor in next.Units.Where(u => u.Owner == next.ActiveFaction))
            {
                var candidates = WorldAi.StrikeCandidates(next, actor.Id, current.Rules.Ai);
                if (candidates.Count > 0) { choice = candidates[0]; break; }
            }
            if (choice == null) break;
            if (args.Contains("--cold-attack-conditions") && current.Rules.Ai.Movement.Extensions?.Scripts is { } runtime)
            {
                // Model a fresh host worker: clear only the diagnostic fixture's
                // result cache before timing. Both implementations keep the same
                // world, VM budget, callbacks and RNG. This is not a game setting.
                var cache = runtime.GetType().GetField("conditionCaches", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(runtime);
                cache?.GetType().GetMethod("Clear")!.Invoke(cache, null);
            }
            Advance("attack", unit: choice.Action.UnitId, target: choice.Action.TargetId);
            if (args.Contains("--ack-dialogues")) AcknowledgeDialogues((op, offer, tag, target) => Advance(op, offer, tag, target: target));
        }
        int firstRound = Session().World.Round, firstCall = calls;
        double elapsedBefore = dispatchMs; long allocatedBefore = allocatedBytes;
        if (args.Contains("--auto-battle"))
            Call("action", new { op = "player_ai_auto_start", autoBattleTurns = 1, revision = Session().Revision });
        else Advance("end");
        while (calls - firstCall < 10000)
        {
            var next = Session().World;
            if (next.PendingDialogue != null && args.Contains("--ack-dialogues"))
            { AcknowledgeDialogues((op, offer, tag, target) => Advance(op, offer, tag, target: target)); continue; }
            if (next.PendingDialogue != null || next.PendingOrderAction != null || next.Phase == TurnPhase.Finished
                || next.Factions.Single(f => f.Id == next.ActiveFaction).Human && !(PlayerAi.Pending(next) || PlayerAi.Automatic(next))) break;
            Advance(args.Contains("--batch") ? "ai_batch" : "ai");
        }
        if (calls - firstCall == 10000) throw new Exception("Turn failed to return within limit");
        var completed = Session().World;
        if (completed.Round != firstRound + 1 || completed.ActiveFaction != Session().PlayerFaction)
            throw new Exception("Full round not completed; story/choice/victory boundary requires its own fixture");
        if (args.Contains("--auto-battle") && (PlayerAi.Control(completed).AutoBattle || PlayerAi.Control(completed).AutoBattleTurnsRemaining != 0
            || (PlayerAi.Control(completed).Tasks?.Count(t => t.Enabled) ?? 0) != (args.Contains("--unplanned-auto") ? 0 : 2)))
            throw new Exception("Automatic expiry lost its task or duration");
        roundResults.Add(new { firstRound, calls = calls - firstCall, dispatchMs = dispatchMs - elapsedBefore,
            allocatedBytes = allocatedBytes - allocatedBefore, units = completed.Units.Count });
    }
    var final = Session().World;
    // End-state retention is measured after all timed requests, with the host
    // kept alive. Desktop private bytes are not Android PSS or peak residency.
    long retainedManagedBytes = GC.GetTotalMemory(forceFullCollection: true);
    using var process = Process.GetCurrentProcess(); process.Refresh();
    long privateBytesAfterCollection = process.PrivateMemorySize64;
    GC.KeepAlive(host);
    double Percentile(double p) => requestsMs.Order().ElementAt(Math.Clamp((int)Math.Ceiling(requestsMs.Count * p) - 1, 0, requestsMs.Count - 1));
    var turn = new { errors = 0, mode = args.Contains("--batch") ? "batch" : "ordinary", calls, dispatchMs, cpuMs, allocatedBytes, final.Round, final.ActiveFaction,
        final.RandomState, final.AiRandomState, finalHash = Hash(WorldSave.Encode(final)),
        sessionHash = Hash(SessionSave.Encode(Session())),
        sequenceHash = trace ? Convert.ToHexStringLower(sequence.GetHashAndReset()) : null,
        requestP50Ms = Percentile(.5), requestP95Ms = Percentile(.95), requestMaxMs = requestsMs.Max(), rounds,
        features = new { cells = world.Cells.Count, units = world.Units.Count, factions = world.Factions.Count,
            skills = bus?.Skills.Count ?? 0, statuses = bus?.Statuses.Count ?? 0, scripts = bus?.Scripts != null,
            layers = WorldUnitLayers.Enabled(world), capacity = world.ArmyCapacity != null,
            jurisdictions = world.Jurisdictions != null, scenarioEvents = world.ScenarioEvents.Count },
        initialWorldHash = beforeHash, scenario, country, contentScale, responseBytes, responseMaxBytes, attacks = attackResults.Count,
        presentationAcknowledgements = true, requestGcCollections, retainedManagedBytes, privateBytesAfterCollection };
    File.WriteAllText(Path.Combine(output, "turn.json"), JsonSerializer.Serialize(turn, new JsonSerializerOptions { WriteIndented = true }));
    File.WriteAllText(Path.Combine(output, "turn-detail.json"), JsonSerializer.Serialize(new { committed, roundResults, attackResults, requestProfile,
        phasesMsNestedDoNotAdd = turnPhases, counts = turnCounts }, new JsonSerializerOptions { WriteIndented = true }));
    File.WriteAllText(Path.Combine(output, "content-reads.json"), JsonSerializer.Serialize(contentReads, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine(JsonSerializer.Serialize(turn));
    if (allocationListener != null)
        File.WriteAllText(Path.Combine(output, "allocation-profile.json"), JsonSerializer.Serialize(allocationListener.Snapshot(),
            new JsonSerializerOptions { WriteIndented = true }));
}

// Diagnostic-only runtime allocation samples. Sampling attributes the allocation
// quantum to its triggering type, not an exact per-type census. Never use this
// run's timings or totals as the serial performance comparison.
sealed class AllocationTypeListener : System.Diagnostics.Tracing.EventListener
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Bytes, long Samples)> totals = new();
    protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
    {
        if (source.Name == "Microsoft-Windows-DotNETRuntime")
            EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Verbose, (System.Diagnostics.Tracing.EventKeywords)1);
    }
    protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs data)
    {
        if (data.EventName?.StartsWith("GCAllocationTick", StringComparison.Ordinal) != true || data.PayloadNames == null || data.Payload == null) return;
        int type = data.PayloadNames.IndexOf("TypeName"), bytes = data.PayloadNames.IndexOf("AllocationAmount64");
        if (type < 0 || bytes < 0 || data.Payload[type] is not string name) return;
        long size = Convert.ToInt64(data.Payload[bytes]);
        totals.AddOrUpdate(name, (size, 1), (_, prior) => (prior.Bytes + size, prior.Samples + 1));
    }
    internal object Snapshot() => new { diagnosticOnly = true, sampledNotExact = true,
        sampledBytes = totals.Values.Sum(v => v.Bytes), samples = totals.Values.Sum(v => v.Samples),
        types = totals.OrderByDescending(p => p.Value.Bytes).Take(40).Select(p => new { type = p.Key, sampledBytes = p.Value.Bytes, samples = p.Value.Samples }) };
}
