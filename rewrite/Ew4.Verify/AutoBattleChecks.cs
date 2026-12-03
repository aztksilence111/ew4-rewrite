using System.Text.Json;
using Ew4.Core;
using Ew4.Persistence;

internal static class AutoBattleChecks
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool value, string label) { checks++; if (!value) throw new InvalidOperationException("Auto battle: " + label); }
        void Reject(Action action, string code) { try { action(); } catch (RuleViolation e) { Check(e.Code == code, "invalid automatic command rejected"); return; } throw new InvalidOperationException(code); }
        var world = WorldChecks.Example();
        world = world with { Units = world.Units.Select(u => u with { Combatant = u.Combatant with {
            Profile = u.Combatant.Profile with { Grade = "0", AttackBands = [new(-1, 1)] } } }).ToArray() };
        var player = world.ActiveFaction;
        var own = world.Units.Single(u => u.Owner == player);
        var turns = new WorldTurnRules { PlayerCamp = world.Factions.Single(f => f.Id == player).Camp };
        var ai = new WorldAiRules { Tactics = LegacyAiTactics.Rules(), ExperienceLevels = new Dictionary<string, int> { ["0"] = 0 } };
        var battle = new WorldBattleRules { ResolveIgnition = false, RecalculateLocalMorale = false, KillDialogueProbability = 0 };
        var unplanned = world;
        foreach (int duration in new[] { 1, 2, 5, 10, 0 })
        {
            var automatic = PlayerAi.StartAutoBattle(unplanned, unplanned.Revision, duration).State;
            Check(PlayerAi.Automatic(automatic) && !PlayerAi.Control(automatic).Enabled,
                "global automatic starts without enabling or inventing a task");
            var queued = PlayerAi.BeginEnd(automatic, automatic.Revision, turns, ai).State;
            Check(PlayerAi.Pending(queued) && PlayerAi.Control(queued).Queue.Contains(own.Id), "unplanned units enter automatic queue");
            var plan = PlayerAi.PlanStep(queued, ai);
            Check(plan.Plan != null && plan.Unit == own.Id, "unplanned unit uses ordinary AI planning");
            var resumed = WorldSave.Decode(WorldSave.Encode(queued), queued.ContentRevision);
            Check(WorldSave.Encode(PlayerAi.ExecuteStep(queued, plan, ai, battle, turns).State).SequenceEqual(
                WorldSave.Encode(PlayerAi.ExecuteStep(resumed, PlayerAi.PlanStep(resumed, ai), ai, battle, turns).State)),
                "unplanned automatic save resumes deterministically");
            var next = queued; int guard = 0;
            while (PlayerAi.Pending(next) && guard++ < 30)
                next = PlayerAi.ExecuteStep(next, PlayerAi.PlanStep(next, ai), ai, battle, turns).State;
            Check(guard < 30 && next.ActiveFaction != player, "unplanned turn finishes normally");
            while (next.ActiveFaction != player) next = WorldTurns.EndTurn(next, next.Revision, turns).State;
            Check(PlayerAi.Control(next).AutoBattleTurnsRemaining == (duration == 0 ? null : duration - 1), "unplanned full rotation counted");
            var off = PlayerAi.StopAutoBattle(automatic, automatic.Revision, player).State;
            Check(!PlayerAi.Automatic(off) && !PlayerAi.Managed(off, off.Units.Single(u => u.Id == own.Id)), "stop restores unplanned units to manual");
        }
        var manual = unplanned with { Units = unplanned.Units.Select(u => u.Owner == player
            ? u with { PlayerControl = new(player, ActionRound: unplanned.Round) } : u).ToArray() };
        manual = PlayerAi.StartAutoBattle(manual, manual.Revision, 1).State;
        manual = PlayerAi.BeginEnd(manual, manual.Revision, turns, ai).State;
        Check(!PlayerAi.Control(manual).Queue.Contains(own.Id), "unplanned automatic respects this-round manual actions");
        var unfinished = PlayerAi.Configure(unplanned, unplanned.Revision, "units", units: [own.Id]).State;
        unfinished = PlayerAi.StartAutoBattle(unfinished, unfinished.Revision, 1).State;
        Check(PlayerAi.Managed(unfinished, unfinished.Units.Single(u => u.Id == own.Id)), "unfinished setup does not exclude units from global automatic");
        world = PlayerAi.Configure(world, world.Revision, "policy", policy: "hold").State;
        world = PlayerAi.Configure(world, world.Revision, "units", units: [own.Id]).State;
        world = PlayerAi.Configure(world, world.Revision, "goal", goal: own.Cell).State;
        world = PlayerAi.Start(world, world.Revision).State;
        Reject(() => PlayerAi.StartAutoBattle(world, world.Revision, 3), "player_ai.duration");
        Reject(() => PlayerAi.StartAutoBattle(world, world.Revision, -1), "player_ai.duration");
        foreach (int duration in new[] { 1, 2, 5, 10, 0 })
        {
            var next = PlayerAi.StartAutoBattle(world, world.Revision, duration).State;
            Check(PlayerAi.Automatic(next), "starts with existing task");
            Check(PlayerAi.Control(next).AutoBattleTurnsRemaining == (duration == 0 ? null : duration), "duration stored");
            int count = duration == 0 ? 12 : duration;
            for (int i = 0; i < count; i++)
            {
                Check(PlayerAi.Automatic(next), "remains automatic before final player turn");
                next = PlayerAi.BeginEnd(next, next.Revision, turns, ai).State;
                // Save in the middle of the player queue, then verify identical continuation.
                var restored = WorldSave.Decode(WorldSave.Encode(next), next.ContentRevision);
                var step = PlayerAi.PlanStep(next, ai);
                var after = PlayerAi.ExecuteStep(next, step, ai, battle, turns).State;
                var resumed = PlayerAi.ExecuteStep(restored, PlayerAi.PlanStep(restored, ai), ai, battle, turns).State;
                Check(WorldSave.Encode(after).SequenceEqual(WorldSave.Encode(resumed)), "saved queue resumes deterministically");
                next = after;
                int guard = 0;
                while (PlayerAi.Pending(next) && guard++ < 20)
                    next = PlayerAi.ExecuteStep(next, PlayerAi.PlanStep(next, ai), ai, battle, turns).State;
                Check(guard < 20, "player queue terminates");
                var control = next.Factions.Single(f => f.Id == player).PlayerAi!;
                Check(control.AutoBattleTurnsRemaining == (duration == 0 ? null : duration - i), "enemy rotation does not debit early");
                Check(control.Tasks!.Single().Enabled, "counter preserves task execution");
                Check(PlayerAi.Order(next.Units.Single(u => u.Id == own.Id)).Policy == "hold", "counter preserves defense policy");
                // Enemy rotation uses the normal turn lifecycle without issuing enemy actions in this unit fixture.
                while (next.ActiveFaction != player) next = WorldTurns.EndTurn(next, next.Revision, turns).State;
                Check(PlayerAi.Control(next).AutoBattleTurnsRemaining == (duration == 0 ? null : duration - i - 1), "one debit per full rotation");
                if (duration != 0 && i == count - 1) Check(!PlayerAi.Automatic(next), "returns manual after exact duration");
            }
            if (duration == 0) Check(PlayerAi.Automatic(next), "unlimited survives twelve rotations");
        }
        var running = PlayerAi.StartAutoBattle(world, world.Revision, 5).State;
        var reserve = own with { Id = "automatic.reserve", Cell = 6 };
        var withReserve = running with { Units = running.Units.Append(reserve).ToArray() };
        var reservePending = PlayerAi.BeginEnd(withReserve, withReserve.Revision, turns, ai).State;
        var lostTaskUnit = PlayerAi.Reconcile(reservePending with { Units = reservePending.Units.Where(u => u.Id != own.Id).ToArray() });
        Check(PlayerAi.Automatic(lostTaskUnit) && PlayerAi.Pending(lostTaskUnit) && !PlayerAi.Control(lostTaskUnit).Enabled
            && PlayerAi.Control(lostTaskUnit).Queue.Contains(reserve.Id), "losing last task unit preserves remaining global automatic queue");
        var taskStopped = PlayerAi.Stop(world, world.Revision).State;
        taskStopped = PlayerAi.StartAutoBattle(taskStopped with { Units = taskStopped.Units.Append(reserve).ToArray() }, taskStopped.Revision, 1).State;
        Check(!PlayerAi.Managed(taskStopped, taskStopped.Units.Single(u => u.Id == own.Id)) && PlayerAi.Managed(taskStopped, reserve),
            "explicitly stopped complete task stays stopped while unassigned army advances");
        var pending = PlayerAi.BeginEnd(running, running.Revision, turns, ai).State;
        var stopped = PlayerAi.StopAutoBattle(pending, pending.Revision, player).State;
        Check(!PlayerAi.Automatic(stopped) && !PlayerAi.Pending(stopped), "stop clears automatic queue");
        Check(PlayerAi.Control(stopped).Tasks!.Single().Enabled && stopped.Units.Single(u => u.Id == own.Id).Cell == own.Cell,
            "stop preserves routes and completed positions");
        var enemy = WorldTurns.EndTurn(running, running.Revision, turns).State;
        Check(enemy.Factions.Single(f => f.Id == player).PlayerAi!.AutoBattleTurnInProgress, "enemy phase retains unfinished rotation");
        var enemyLoaded = WorldSave.Decode(WorldSave.Encode(enemy), enemy.ContentRevision);
        var returned = WorldTurns.EndTurn(enemy, enemy.Revision, turns).State;
        var loadedReturned = WorldTurns.EndTurn(enemyLoaded, enemyLoaded.Revision, turns).State;
        Check(WorldSave.Encode(returned).SequenceEqual(WorldSave.Encode(loadedReturned)) && PlayerAi.Control(returned).AutoBattleTurnsRemaining == 4,
            "saved enemy phase debits exactly once on return");
        var stoppedEnemy = PlayerAi.StopAutoBattle(enemy, enemy.Revision, player).State;
        Check(stoppedEnemy.ActiveFaction == enemy.ActiveFaction && !stoppedEnemy.Factions.Single(f => f.Id == player).PlayerAi!.AutoBattle,
            "stop during enemy turn does not rewind enemy");
        var legacy = PlayerAi.Configure(world with { Factions = world.Factions.Select(f => f.Id == player ? f with {
            PlayerAi = PlayerAi.Control(world) with { Tasks = PlayerAi.Control(world).Tasks!.Select(t => t with { Enabled = false }).ToArray(), Enabled = false } } : f).ToArray() },
            world.Revision, "auto", autoBattle: true).State;
        Check(PlayerAi.Automatic(legacy), "legacy automatic checkbox also supports global operation without active tasks");
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var oldControl = JsonSerializer.Deserialize<PlayerAiControl>("{\"enabled\":true,\"autoBattle\":true}", options)!;
        Check(oldControl.AutoBattleTurnsRemaining == null, "old unlimited save defaults preserved");
        return checks;
    }
}
