using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Persistence;

internal static class PlayerAiProductionChecks
{
    public static int Run(string root, string output)
    {
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) throw new InvalidOperationException("Player production: " + label); }
        var basis = WorldChecks.Example();
        string player = basis.ActiveFaction;
        var actor = basis.Units.Single(u => u.Owner == player);
        var enemy = basis.Units.Single(u => u.Owner != player);
        var template = actor.Combatant with { Profile = actor.Combatant.Profile with { Grade = "0", AttackBands = [new(-1, 1)] } };
        actor = actor with { Cell = 0, Combatant = template };
        enemy = enemy with { Cell = 8, Combatant = template };
        var world = basis with {
            Width = 9, Height = 1, Units = [actor, enemy],
            Cells = Enumerable.Range(0, 9).Select(i => new CellState { Owner = i == 8 ? enemy.Owner : player,
                BuildingKind = i == 0 ? "city" : null, BuildingLevel = i == 0 ? 1 : 0 }).ToArray(),
            Factions = basis.Factions.Select(f => f with { Resources = new(1000, 1000, 1000), Survival = new(true, true, []),
                Recruitment = new Dictionary<string, RecruitmentGrant> { ["recruit"] = new("0") } }).ToArray()
        };
        var ai = new WorldAiRules { ExperienceLevels = new Dictionary<string, int> { ["0"] = 0 },
            Tactics = new() { Grades = new Dictionary<string, float> { ["0"] = 1 }, Buildings = new Dictionary<string, AiBuildingValue> { ["city"] = new(1000, 10) } } };
        var turns = new WorldTurnRules { Buildings = [new("city", 1, new(0, 0, 100))], VeterancyHealing = new Dictionary<string, int> { ["0"] = 0 } };
        var battle = new WorldBattleRules { ResolveIgnition = false, RecalculateLocalMorale = false, KillDialogueProbability = 0 };
        var offer = new RecruitmentOffer { Id = "recruit", Template = template, Cost = new(30, 5, 10), BuildingKinds = ["city"], PerTurnLimit = 1 };
        var production = new WorldProductionRules { Offers = new Dictionary<string, RecruitmentOffer> { [offer.Id] = offer },
            Groups = [new("infantry", [offer.Id])], Tasks = [new("recruit", 1)], Recruit = new() { Pressure = [new(0, 0)], LowValueSkipChance = 0 } };
        WorldState Begin(WorldState source) => PlayerAi.BeginEnd(PlayerAi.StartAutoBattle(source, source.Revision, 2).State, source.Revision + 1, turns, ai).State;
        PlayerAiStep Plan(WorldState source) => PlayerAi.PlanStep(source, ai, production, turns);
        WorldChange Execute(WorldState source, PlayerAiStep step) => PlayerAi.ExecuteStep(source, step, ai, battle, turns, production);
        int successes = 0, failures = 0;
        foreach (bool occupied in new[] { false, true })
        foreach (ulong seed in Enumerable.Range(1, 64).Select(i => (ulong)i))
        {
            var pending = Begin(world with { AiRandomState = seed, Units = occupied ? [actor, enemy] : [enemy] });
            byte[] before = WorldSave.Encode(pending);
            var expected = WorldAi.PlanProduction(pending, ai, production, turns);
            var plan = Plan(pending);
            Check(plan.Production == expected, "uses the exact shared enemy production plan and draws");
            Check(WorldSave.Encode(pending).SequenceEqual(before), "planning does not mutate treasury or world");
            using var sliced = new PlayerAi.StepWork(pending, ai, PlanningInputOwnership.Detached, production, turns);
            int slices = 0; while (!sliced.Advance() && slices++ < 1000) { }
            Check(slices < 1000 && JsonSerializer.Serialize(sliced.Result) == JsonSerializer.Serialize(plan), "yielded production plan agrees with synchronous plan");
            var saved = WorldSave.Decode(before, pending.ContentRevision);
            var actual = Execute(pending, plan);
            Check(WorldSave.Encode(actual.State).SequenceEqual(WorldSave.Encode(Execute(saved, Plan(saved)).State)), "save before production resumes both RNGs and state");
            if (expected.Command is AiRecruitCommand recruit)
            {
                successes++;
                var shared = WorldAi.ExecuteProduction(pending, expected, production, ai);
                Check(WorldSave.Encode(actual.State).SequenceEqual(WorldSave.Encode(shared.State)), "same exact recruitment commit as ordinary AI");
                var funds = actual.State.Factions.Single(f => f.Id == player).Resources;
                Check(funds == new Resources(970, 995, 990), "recruitment spends real money industry and food");
                Check(actual.Notices.Any(n => n.Kind == "unit.recruited") && actual.State.Units.Count == pending.Units.Count + 1, "unit appears through real recruitment notice");
                var born = actual.State.Units.Single(u => u.Id == recruit.NewUnitId);
                Check(born.Acted && born.RemainingMovement == 0 && !PlayerAi.Control(actual.State).Queue.Contains(born.Id), "new recruitment retains its spent-action rule");
                Check(PlayerAi.Control(actual.State).AutoBattleTurnsRemaining == 2 && PlayerAi.Pending(actual.State), "production does not debit a full auto turn or discard queue");
                var afterSave = WorldSave.Decode(WorldSave.Encode(actual.State), actual.State.ContentRevision);
                Check(Plan(afterSave).Production?.Command is not AiRecruitCommand, "saved per-turn recruitment limit prevents duplicate recruitment");
                if (occupied) Check(actual.Movements.Single().Unit == actor.Id && actual.State.Units.Single(u => u.Id == actor.Id).Cell != actor.Cell, "shared relocation releases occupied recruitment site");
            }
            else { failures++; Check(actual.State.RandomState == pending.RandomState || actual.Notices.Any(n => n.Kind == "battle.damage"), "production failure does not inject combat random draws"); }
        }
        Check(successes > 0 && failures > 0, "deterministic seeds exercise production and fallback");
        var protectedSources = new[] {
            world with { Units = [actor with { PlayerControl = new(player, ActionRound: world.Round) }, enemy] },
            world with { Units = [actor with { Acted = true }, enemy] }
        };
        foreach (var source in protectedSources)
        foreach (ulong seed in Enumerable.Range(1, 24).Select(i => (ulong)i))
            Check(Plan(Begin(source with { AiRandomState = seed })).Production?.Command is not AiRecruitCommand, "used human units are never relocated for recruitment");
        var task = PlayerAi.Configure(world, world.Revision, "policy", policy: "hold", ai: ai).State;
        task = PlayerAi.Configure(task, task.Revision, "units", units: [actor.Id], ai: ai).State;
        task = PlayerAi.Configure(task, task.Revision, "goal", goal: 0, ai: ai).State;
        task = PlayerAi.Start(task, task.Revision, ai).State;
        var taskOnly = PlayerAi.BeginEnd(task, task.Revision, turns, ai).State;
        Check(Plan(taskOnly).Production == null, "route-only task retains its chosen control scope");
        foreach (bool stopped in new[] { false, true })
        {
            var source = stopped ? PlayerAi.Stop(task, task.Revision).State : task;
            var pending = Begin(source);
            Check(Plan(pending).Production?.Command is not AiRecruitCommand, "active and stopped guard assignments retain their station");
            Check(PlayerAi.Control(pending).Tasks!.Single().Draft.Goal == 0, "production keeps saved objective");
        }
        foreach (var source in new[] {
            world with { Units = [enemy], Factions = world.Factions.Select(f => f with { Resources = new(0, 0, 0) }).ToArray() },
            world with { Units = [enemy], Cells = world.Cells.Select(c => c with { Owner = enemy.Owner }).ToArray() },
            world with { Units = [enemy], Factions = world.Factions.Select(f => f with { Recruitment = new Dictionary<string, RecruitmentGrant>() }).ToArray() }
        })
        {
            var pending = Begin(source);var plan = Plan(pending);
            Check(plan.Production?.Command == null, "resources capacity ownership and unlock gates remain enforced");
            Check(Execute(pending, plan).State.ActiveFaction != player, "empty army and failed production still end the turn");
        }
        Check(Plan(Begin(world with { Units = [actor with { Cell = 1 }, enemy], Limits = new() { UnitsPerFaction = 1 } })).Production?.Command == null,
            "full army capacity blocks recruitment at an otherwise empty city");
        var ready = Enumerable.Range(1, 128).Select(i => Begin(world with { Units = [enemy], AiRandomState = (ulong)i }))
            .First(w => Plan(w).Production?.Command is AiRecruitCommand);
        var stoppedAuto = PlayerAi.StopAutoBattle(ready, ready.Revision, player).State;
        try { Execute(stoppedAuto, Plan(ready)); throw new Exception("Stopped production committed"); }
        catch (RuleViolation e) { Check(e.Code == "player_ai.inactive", "stop rejects an uncommitted production plan"); }
        var stale = ready with { AiRandomState = ready.AiRandomState + 1 };
        try { Execute(stale, Plan(ready)); throw new Exception("Stale production committed"); }
        catch (RuleViolation e) { Check(e.Code == "player_ai.stale_production", "RNG mismatch rejects stale production"); }
        var produced = Execute(ready, Plan(ready)).State;
        string recruitedId = produced.Units.Single(u => u.Owner == player).Id;
        int guard = 0;
        while (PlayerAi.Pending(produced) && guard++ < 20) produced = Execute(produced, Plan(produced)).State;
        while (produced.ActiveFaction != player && guard++ < 30) produced = WorldTurns.EndTurn(produced, produced.Revision, turns).State;
        var queuedNext = PlayerAi.BeginEnd(produced, produced.Revision, turns, ai).State;
        Check(PlayerAi.Control(queuedNext).Queue.Contains(recruitedId), "new unit joins automatic queue on its next legal turn");
        int api = RunApi(root, output, Check);
        return checks + api;
    }

    private static int RunApi(string root, string output, Action<bool, string> check)
    {
        byte[] Read(string path) => File.ReadAllBytes(Path.Combine(root, "rewrite/data", path.StartsWith("data/") ? "legacy/" + path[5..] : path));
        var content = new ClientContent(Read, Directory.GetFiles(Path.Combine(root, "rewrite/data/original"), "*.btl"));
        var start = content.Start("conquest1", "fra");
        var initial = start.Session.World;string player = initial.ActiveFaction;
        int city = Enumerable.Range(0, initial.Cells.Count).First(i => initial.Cells[i].Owner == player && initial.Cells[i].BuildingKind == "city");
        var world = initial with { Units = initial.Units.Where(u => u.Owner != player).ToArray(),
            Factions = initial.Factions.Select(f => f.Id == player ? f with { Resources = new(100000, 100000, 100000) } : f).ToArray() };
        world = PlayerAi.StartAutoBattle(world, world.Revision, 1).State;
        var production = start.Rules.Production[player];PlayerAiStep plan = null!;
        for (ulong seed = 1; seed < 1000; seed++)
        {
            world = world with { AiRandomState = seed };
            var queued = PlayerAi.BeginEnd(world, world.Revision, start.Rules.Turns, start.Rules.Ai).State;
            plan = PlayerAi.PlanStep(queued, start.Rules.Ai, production, start.Rules.Turns);
            if (plan.Production?.Command is AiRecruitCommand { Fortress: false }) break;
        }
        check(plan.Production?.Command is AiRecruitCommand { Fortress: false }, "real scenario has a reachable human recruitment plan");
        string browserSlot = Path.Combine(output, "browser-profile/saves/mode-2/slot-1.json");
        Directory.CreateDirectory(Path.GetDirectoryName(browserSlot)!);
        var manual = PlayerAi.StopAutoBattle(world, world.Revision, player).State;
        File.WriteAllBytes(browserSlot, JsonSerializer.SerializeToUtf8Bytes(new ClientSlot("conquest1", "fra",
            SessionSave.Encode(start.Session with { World = manual })), ClientGame.Json));
        var snapshots = new List<byte[]>();var results = new List<object>();
        foreach (string branch in new[] { "ai", "batch", "compact" })
        {
            string folder = Path.Combine(output, branch),slot = Path.Combine(folder, "saves/mode-2/slot-1.json");
            Directory.CreateDirectory(Path.GetDirectoryName(slot)!);
            File.WriteAllBytes(slot, JsonSerializer.SerializeToUtf8Bytes(new ClientSlot("conquest1", "fra", SessionSave.Encode(start.Session with { World = world })), ClientGame.Json));
            var host = new ClientGame(content, folder);
            JsonElement Call(string route, object command)
            {
                using var response = JsonDocument.Parse(host.Dispatch("/api/" + route, JsonSerializer.Serialize(command, ClientGame.Json)));
                check(response.RootElement.GetProperty("ok").GetBoolean(), branch + " " + route);
                return response.RootElement.GetProperty("data").Clone();
            }
            var view = Call("load", new { slot = 1, mode = 2 });long revision = view.GetProperty("revision").GetInt64();
            int steps = 0;var progressSamples = new List<object>();
            while (view.GetProperty("activeFaction").GetString() == player && steps++ < 300)
            {
                var next = Call("action", new { op = branch == "ai" ? "ai" : "ai_batch", compact = branch == "compact", revision });
                if (next.TryGetProperty("progressOnly", out var progress) && progress.GetBoolean())
                {
                    revision = next.GetProperty("revision").GetInt64();if (steps < 12 || steps % 30 == 0) progressSamples.Add(next.Clone());
                    if (next.GetProperty("activeFaction").GetString() != player) { view = Call("action", new { op = "state", revision });break; }
                    continue;
                }
                if (branch != "ai") { check(next.GetProperty("error").ValueKind == JsonValueKind.Null, branch + " no partial failure");next = next.GetProperty("state"); }
                view = next;revision = view.GetProperty("revision").GetInt64();
            }
            if (steps >= 300) File.WriteAllText(Path.Combine(output, "incomplete-" + branch + ".json"), JsonSerializer.Serialize(new { steps, revision, view, progressSamples }, ClientGame.Json));
            check(steps < 300, branch + " production and empty initial queue complete");
            check(view.GetProperty("units").EnumerateArray().Any(u => u.GetProperty("owner").GetString() == player), branch + " real API recruited from an empty player army");
            Call("save", new { slot = 2, mode = 2 });
            var saved = JsonSerializer.Deserialize<ClientSlot>(File.ReadAllBytes(Path.Combine(folder, "saves/mode-2/slot-2.json")), ClientGame.Json)!;
            snapshots.Add(saved.Session);results.Add(new { branch, steps, revision });
        }
        check(snapshots.All(s => s.SequenceEqual(snapshots[0])), "ordinary batch and yielded compact production preserve entire session and both RNGs");
        File.WriteAllText(Path.Combine(output, "api-results.json"), JsonSerializer.Serialize(new { scenario = "conquest1", player, city, results, errors = 0 }));
        return 0;
    }
}
