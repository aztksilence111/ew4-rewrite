using System.Text.Json;
using System.Reflection;
using Ew4.Client;
using Ew4.Core;
using Ew4.Persistence;

internal static class AiBatchChecks
{
    public static int Run(ClientContent content, string folder)
    {
        int checks = 0;
        var tokens = new Dictionary<ClientGame, string>();
        void Check(bool pass, string label) { checks++; if (!pass) throw new InvalidOperationException("AI batch: " + label); }
        JsonElement Call(ClientGame host, string route, object command)
        {
            using var doc = JsonDocument.Parse(host.Dispatch("/api/" + route, JsonSerializer.Serialize(command, ClientGame.Json)));
            bool ok = doc.RootElement.GetProperty("ok").GetBoolean();
            Check(ok, ok ? route : $"{route} failed: {doc.RootElement.GetRawText()}");
            if (doc.RootElement.TryGetProperty("viewToken", out var token) && token.ValueKind == JsonValueKind.String)
                tokens[host] = token.GetString()!;
            return doc.RootElement.GetProperty("data").Clone();
        }
        var initial = content.Start("conquest1", "fra").Session;
        ClientGame Host(string name, GameSession session, ClientContent? overrideContent = null)
        {
            string path = Path.Combine(folder, "ai-batch", name);
            Directory.CreateDirectory(path);
            File.WriteAllBytes(Path.Combine(path, "slot-6.json"), JsonSerializer.SerializeToUtf8Bytes(
                new ClientSlot("conquest1", "fra", SessionSave.Encode(session)), ClientGame.Json));
            var host = new ClientGame(overrideContent ?? content, path);
            Call(host, "load", new { slot = 6 });
            return host;
        }
        var ordinary = Host("ordinary", initial);
        var recoveryHost = Host("presentation-recovery", initial);
        var firstToken = tokens[recoveryHost];
        var acknowledged = Call(recoveryHost, "action", new { op = "end", revision = initial.Revision, delta = true, viewToken = firstToken });
        Check(acknowledged.GetProperty("cells").ValueKind == JsonValueKind.Null
            && acknowledged.GetProperty("baseViewToken").GetString() == firstToken, "Acknowledged baseline was not used");
        var recovered = Call(recoveryHost, "action", new { op = "ai", revision = acknowledged.GetProperty("revision").GetInt64(), delta = true, viewToken = firstToken });
        Check(recovered.GetProperty("cells").ValueKind == JsonValueKind.Array && recovered.GetProperty("baseViewToken").ValueKind == JsonValueKind.Null,
            "Lost or foreign presentation token did not force a full recovery");
        var batched = Host("batched", initial);
        var normal = Call(ordinary, "action", new { op = "end", revision = initial.Revision });
        var fast = Call(batched, "action", new { op = "end", revision = initial.Revision });
        var fastCells = fast.GetProperty("cells").EnumerateArray().Select(c => c.Clone()).ToArray();
        int total = 0, batches = 0, handoffs = 0;
        while (fast.GetProperty("activeFaction").GetString() != fast.GetProperty("playerFaction").GetString()
            && fast.GetProperty("phase").GetString() != "Finished" && fast.GetProperty("dialogue").ValueKind == JsonValueKind.Null)
        {
            var batch = Call(batched, "action", new { op = "ai_batch", revision = fast.GetProperty("revision").GetInt64() });
            int steps = batch.GetProperty("steps").GetInt32();
            Check(steps is > 0 and <= 32 && batch.GetProperty("error").ValueKind == JsonValueKind.Null, "bounded batch progressed");
            string batchFaction = fast.GetProperty("activeFaction").GetString()!;
            for (int i = 0; i < steps; i++)
            {
                Check(normal.GetProperty("activeFaction").GetString() == batchFaction, "batch returns at faction handoff for progress display");
                normal = Call(ordinary, "action", new { op = "ai", revision = normal.GetProperty("revision").GetInt64() });
            }
            fast = batch.GetProperty("state");
            if (fast.GetProperty("activeFaction").GetString() != batchFaction) handoffs++;
            if (fast.GetProperty("cells").ValueKind == JsonValueKind.Null)
                foreach (var update in fast.GetProperty("cellUpdates").EnumerateArray()) fastCells[update.GetProperty("cell").GetInt32()] = update.GetProperty("value").Clone();
            else fastCells = fast.GetProperty("cells").EnumerateArray().Select(c => c.Clone()).ToArray();
            Check(fastCells.Select(c => c.GetRawText()).SequenceEqual(normal.GetProperty("cells").EnumerateArray().Select(c => c.GetRawText())), "cell deltas equal full projection");
            Check(normal.GetProperty("revision").GetInt64() == fast.GetProperty("revision").GetInt64(), "equal step counts");
            // Compare actual durable sessions, including RNG, events, account and result fields.
            Call(ordinary, "save", new { slot = 5 });Call(batched, "save", new { slot = 5 });
            ClientSlot Read(string name) => JsonSerializer.Deserialize<ClientSlot>(File.ReadAllBytes(Path.Combine(folder, "ai-batch", name, "slot-5.json")), ClientGame.Json)!;
            Check(Read("ordinary").Session.SequenceEqual(Read("batched").Session), "identical session bytes at batch boundary");
            ClientSlot Auto(string name) => JsonSerializer.Deserialize<ClientSlot>(File.ReadAllBytes(Path.Combine(folder, "ai-batch", name, "saves/mode-2/slot-0.json")), ClientGame.Json)!;
            Check(Auto("ordinary").Session.SequenceEqual(Auto("batched").Session), "same automatic recovery boundary");
            total += steps;batches++;
            Check(total < 2000, "turn terminates");
        }
        Check(total > 32 && batches < total, "real original turn batched");
        Check(handoffs > 1, "progress crosses multiple original factions");
        var stale = JsonDocument.Parse(batched.Dispatch("/api/action", JsonSerializer.Serialize(new { op = "ai_batch", revision = -1 })));
        Check(stale.RootElement.GetProperty("code").GetString() == "client.stale", "stale batch rejected");
        stale.Dispose();
        var aiWorld = initial.World with { ActiveFaction = initial.World.Factions.First(f => !f.Human).Id };
        var compactHost = Host("compact", initial with { World = aiWorld });
        var compactReference = Host("compact-reference", initial with { World = aiWorld });
        var gameField = typeof(ClientGame).GetField("game", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var pendingField = typeof(ClientGame).GetField("pendingAiStep", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Ew4.Legacy.LegacyScenarioStart Current(ClientGame host) => (Ew4.Legacy.LegacyScenarioStart)gameField.GetValue(host)!;
        WorldAi.StepWork Partial()
        {
            var current = Current(compactHost);
            var work = new WorldAi.StepWork(current.Session.World, current.Rules.Ai,
                current.Rules.Production[current.Session.World.ActiveFaction], current.Rules.Turns);
            pendingField.SetValue(compactHost, work);
            return work;
        }
        foreach (string route in new[] { "action", "catalog" })
        {
            Partial();
            Call(compactHost, route, new { op = "state" });
            Check(pendingField.GetValue(compactHost) == null, "refresh and non-batch routes discard pending planning");
        }
        var compactStart = Current(compactHost);
        var presentation = Call(compactHost, "action", new { op = "state" });
        string viewToken = tokens[compactHost];
        var compactCells = presentation.GetProperty("cells").EnumerateArray().Select(c => c.Clone()).ToArray();
        var compactUnits = presentation.GetProperty("units").EnumerateArray().ToDictionary(u => u.GetProperty("id").GetString()!, u => u.Clone());
        var partial = Partial();
        using (PlanningScope.Begin(compactStart.Rules.Ai, compactStart.Rules.Production[aiWorld.ActiveFaction], compactStart.Rules.Turns)) partial.Advance();
        int compactSteps = 0;
        while (Current(compactHost).Session.World.ActiveFaction == aiWorld.ActiveFaction)
        {
            var before = Current(compactHost).Session;
            var response = Call(compactHost, "action", new { op = "ai_batch", revision = before.Revision, compact = true,
                delta = true, viewToken });
            int advanced = response.GetProperty("steps").GetInt32();
            bool progressOnly = response.TryGetProperty("progressOnly", out var progress) && progress.GetBoolean();
            Check(advanced is >= 0 and <= 32, "compact batch has bounded commits");
            if (advanced == 0)
                Check(progressOnly && response.GetProperty("planning").GetBoolean()
                    && response.GetProperty("revision").GetInt64() == before.Revision, "partial planning keeps revision and reports progress");
            for (int i = 0; i < advanced; i++)
                Call(compactReference, "action", new { op = "ai", revision = Current(compactReference).Session.Revision });
            Check(SessionSave.Encode(Current(compactHost).Session).SequenceEqual(SessionSave.Encode(Current(compactReference).Session)),
                "compact continuation matches ordinary decisions and durable RNG");
            if (!progressOnly)
            {
                Check(response.GetProperty("error").ValueKind == JsonValueKind.Null, "compact boundary has no error");
                var nextView = response.GetProperty("state");
                Check(nextView.GetProperty("baseViewToken").GetString() == viewToken
                    && nextView.GetProperty("cells").ValueKind == JsonValueKind.Null, "Progress-only revisions lost the acknowledged presentation baseline");
                foreach (var update in nextView.GetProperty("cellUpdates").EnumerateArray()) compactCells[update.GetProperty("cell").GetInt32()] = update.GetProperty("value").Clone();
                foreach (var id in nextView.GetProperty("removedUnits").EnumerateArray()) compactUnits.Remove(id.GetString()!);
                foreach (var unitView in nextView.GetProperty("unitUpdates").EnumerateArray()) compactUnits[unitView.GetProperty("id").GetString()!] = unitView.Clone();
                var complete = Call(compactReference, "action", new { op = "state" });
                Check(compactCells.Zip(complete.GetProperty("cells").EnumerateArray()).All(p => JsonElement.DeepEquals(p.First, p.Second)), "Compact cell reconstruction differs from full state");
                var orderedUnits = nextView.GetProperty("unitOrder").EnumerateArray().Select(id => compactUnits[id.GetString()!]);
                Check(orderedUnits.Zip(complete.GetProperty("units").EnumerateArray()).All(p => JsonElement.DeepEquals(p.First, p.Second)), "Compact unit reconstruction differs from full state");
                viewToken = tokens[compactHost];
            }
            compactSteps += advanced;
            Check(compactSteps < 2000, "compact faction terminates");
        }
        Check(pendingField.GetValue(compactHost) == null && compactSteps > 0, "handoff clears pending planning");
        Partial();
        using (var staleCompact = JsonDocument.Parse(compactHost.Dispatch("/api/action", "{\"op\":\"ai_batch\",\"compact\":true,\"revision\":-1}")))
            Check(staleCompact.RootElement.GetProperty("code").GetString() == "client.stale" && pendingField.GetValue(compactHost) == null,
                "stale request discards pending planning");
        var popupEvent = new ScriptedScenarioEvent { Id = "batch-popup", Popup = new ScenarioPopup { Text = "Batch boundary" } };
        var popupWorld = aiWorld with { ScenarioEvents = [popupEvent], ScenarioPlayerFaction = initial.PlayerFaction };
        var popupHost = Host("popup", initial with { World = popupWorld });
        var popupBatch = Call(popupHost, "action", new { op = "ai_batch", revision = initial.Revision, compact = true });
        Check(popupBatch.GetProperty("steps").GetInt32() == 1 && popupBatch.GetProperty("state").GetProperty("scenarioPopup").ValueKind == JsonValueKind.Object,
            "new choice interrupts batch immediately after its commit");
        var shock = new ExtensionSkill { Id = "test.batch-shock", Kind = "active", Order = new() {
            Mode = "morale", Recipients = new() { Own = false }, Bonus = new() { Morale = -3 } } };
        var protection = new ExtensionSkill { Id = "test.batch-protection", NameKey = "test.batch-protection",
            Order = new() { Event = "morale", Plan = "choose_confusion_protection" } };
        var originalRead = (Func<string, byte[]>)typeof(ClientContent).GetField("read", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(content)!;
        var reactionContent = new ClientContent(path => path switch {
            "rewrite/extension.json" => JsonSerializer.SerializeToUtf8Bytes(new { schema = 1, apiVersion = 3,
                skills = new[] { "rewrite/batch-skills.json" } }, ClientGame.Json),
            "rewrite/batch-skills.json" => JsonSerializer.SerializeToUtf8Bytes(new[] { shock, protection }, ClientGame.Json),
            _ => originalRead(path)
        }, content.Scenarios.Select(s => s.Id + ".btl"));
        var reactionStart = reactionContent.Start("conquest1", "fra").Session;
        var reactionWorld = reactionStart.World;
        string player = reactionStart.PlayerFaction;
        string enemy = reactionWorld.Factions.First(f => !f.Human && !reactionWorld.DiplomacyNeutralCamps.Contains(f.Camp)
            && !WorldDiplomacy.Allied(reactionWorld, player, f.Id)).Id;
        var occupied = reactionWorld.Units.Select(u => u.Cell).ToHashSet();
        var emptyLand = Enumerable.Range(0, reactionWorld.Cells.Count).Where(i =>
            !occupied.Contains(i) && reactionWorld.Cells[i] is { BuildingKind: null, Terrain.Sea: false } c && c.Terrain.CanTraverse()).ToHashSet();
        var map = new HexMap(reactionWorld.Width, reactionWorld.Height);
        IEnumerable<int> Neighbors(int cell) => Enumerable.Range(0, 6).Select(d => map.Neighbor(cell, d));
        var positions = (from actorCell in emptyLand
                         where Neighbors(actorCell).All(c => !occupied.Contains(c))
                         from targetCell in Neighbors(actorCell).Where(emptyLand.Contains)
                         from guardCell in Neighbors(targetCell).Where(c => c != actorCell && emptyLand.Contains(c)
                             && map.Distance(actorCell, c) == 2)
                         select (actorCell, targetCell, guardCell)).First();
        var actor = reactionWorld.Units.First(u => u.Owner == enemy && !u.Combatant.AtSea && u.Combatant.ConstructionTurns == 0);
        var defenders = reactionWorld.Units.Where(u => u.Owner == player && !u.Combatant.AtSea).Take(2).ToArray();
        UnitState Place(UnitState unit, int cell, ExtensionSkill? skill = null) => unit with {
            Cell = cell, Combatant = unit.Combatant with { BuildingKind = null, SkillSlots = skill == null ? [] : [new(skill.Id, "test.batch")] } };
        reactionWorld = reactionWorld with { ActiveFaction = enemy, Units = reactionWorld.Units.Select(u =>
            u.Id == actor.Id ? Place(u, positions.actorCell, shock) :
            u.Id == defenders[0].Id ? Place(u, positions.targetCell) :
            u.Id == defenders[1].Id ? Place(u, positions.guardCell, protection) : u).ToArray() };
        reactionStart = reactionStart with { Revision = reactionWorld.Revision + 5, World = reactionWorld };
        var reactionFast = Host("reaction-fast", reactionStart, reactionContent);
        var reactionNormal = Host("reaction-normal", reactionStart, reactionContent);
        var reaction = Call(reactionFast, "action", new { op = "ai_batch", revision = reactionStart.Revision, compact = true });
        var ordinaryReaction = Call(reactionNormal, "action", new { op = "ai", revision = reactionStart.Revision });
        Check(reaction.GetProperty("steps").GetInt32() == 1 && !reaction.TryGetProperty("progressOnly", out _)
            && reaction.GetProperty("error").ValueKind == JsonValueKind.Null
            && reaction.GetProperty("state").GetProperty("orderReaction").GetProperty("source").GetString() == defenders[1].Id,
            "compact Mod step returns the pending reaction without requesting another batch");
        Check(SessionSave.Encode(Current(reactionFast).Session).SequenceEqual(SessionSave.Encode(Current(reactionNormal).Session)),
            "compact Mod step matches ordinary pending state and both RNG streams");
        long reactionRevision = reaction.GetProperty("state").GetProperty("revision").GetInt64();
        Check(reactionRevision == ordinaryReaction.GetProperty("revision").GetInt64(), "compact reaction exposes the current session revision");
        foreach (var host in new[] { reactionFast, reactionNormal })
        {
            var resumed = Call(host, "action", new { op = "order_response", revision = reactionRevision, mode = 1 });
            Check(resumed.GetProperty("orderReaction").ValueKind == JsonValueKind.Null, "reaction can be accepted at the returned revision");
        }
        Check(SessionSave.Encode(Current(reactionFast).Session).SequenceEqual(SessionSave.Encode(Current(reactionNormal).Session)),
            "resolving the Mod reaction preserves identical state and both RNG streams");
        var failedWorld = aiWorld with { ScenarioPlayerFaction = initial.PlayerFaction, ScenarioEvents = [new ScriptedScenarioEvent {
            Id = "batch-failure", Effects = [new ScenarioEffect { Type = "money", Value = -long.MaxValue }] }] };
        var failedHost = Host("failure", initial with { World = failedWorld });
        var failedBefore = Call(failedHost, "action", new { op = "state" });
        var failedBatch = Call(failedHost, "action", new { op = "ai_batch", revision = initial.Revision, compact = true });
        Check(failedBatch.GetProperty("error").GetProperty("code").GetString() == "scenario.resources", "rule error returned with snapshot");
        Check(failedBatch.GetProperty("state").GetRawText() == failedBefore.GetRawText(), "failed commit retains authoritative state");
        foreach (var (name, world) in new[] {
            ("human", initial.World),
            ("dialogue", popupWorld with { PendingDialogue = ScenarioRules.DialogueId(popupEvent.Id), TriggeredScenarioEvents = [popupEvent.Id] }),
            ("victory", initial.World with { Phase = TurnPhase.Finished, Outcome = BattleOutcome.Victory }),
            ("defeat", initial.World with { Phase = TurnPhase.Finished, Outcome = BattleOutcome.Defeat }) })
        {
            var host = Host(name, initial with { World = world });
            var before = Call(host, "action", new { op = "state" });
            var batch = Call(host, "action", new { op = "ai_batch", revision = before.GetProperty("revision").GetInt64(), compact = true });
            Check(batch.GetProperty("steps").GetInt32() == 0, name + " stops without committing");
            Check(batch.GetProperty("state").GetRawText() == before.GetRawText(), name + " retains final state projection");
        }
        return checks;
    }
}
