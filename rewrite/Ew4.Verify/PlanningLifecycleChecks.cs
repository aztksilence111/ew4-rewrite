using Ew4.Core;
using Ew4.Persistence;

internal static class PlanningLifecycleChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) throw new InvalidOperationException(label); }
        WorldState Fixture()
        {
            var fixture = WorldChecks.Example();
            return fixture with { Units = fixture.Units.Select(u => u with {
                Combatant = u.Combatant with { Profile = u.Combatant.Profile with { Grade = "0" } } }).ToArray() };
        }
        var world = Fixture();
        var ai = new WorldAiRules { Tactics = LegacyAiTactics.Rules(), ExperienceLevels = new Dictionary<string, int> { ["0"] = 0 } };
        var production = new WorldProductionRules();
        var turns = new WorldTurnRules();
        using (var context = new PlanningTaskContext(world))
        {
            PlanningQueries first;
            using (PlanningScope.BeginTask(context))
            {
                first = PlanningScope.Queries(context.World)!;
                first.ValidateReadSource();
                _ = first.Occupants; _ = first.Targets;
                first.Ai(ai).Sites[0] = null!;
            }
            Check(!PlanningScope.IsValidated(context.World), "Task proof leaked into ambient scope");
            ((CellState[])world.Cells)[0] = world.Cells[0] with { Owner = "missing" };
            using (PlanningScope.BeginTask(context))
            {
                var next = PlanningScope.Queries(context.World)!;
                Check(ReferenceEquals(first, next), "Task rebuilt spatial queries after yield");
                Check(!next.Ai(ai).Sites.ContainsKey(0), "Task retained mutable-rule facts after yield");
                context.World.Validate();
                using (PlanningScope.Suspend()) { }
                Check(!ReferenceEquals(first, PlanningScope.Queries(context.World)), "Unknown callback retained task queries");
                Check(context.World.Cells[0].Owner != "missing", "Caller cells entered private task");
            }
        }
        world = Fixture();
        byte[] original = WorldSave.Encode(world);
        using (var task = new WorldAi.StepWork(world, ai, production, turns, PlanningInputOwnership.Detached))
        {
            int slices = 0;
            while (!task.Advance()) Check(++slices < 1000, "Prepared enemy task did not terminate");
            Check(original.SequenceEqual(WorldSave.Encode(world)), "Prepared task wrote durable state or RNG");
            var expected = WorldAi.PlanStep(world, ai, production, turns);
            Check(System.Text.Json.JsonSerializer.Serialize(task.Result) == System.Text.Json.JsonSerializer.Serialize(expected),
                "Prepared enemy decisions changed");
            task.Dispose(); task.Dispose();
            Check(!task.Matches(world, ai, production, turns), "Disposed task still matched source");
            try { task.Advance(); throw new InvalidOperationException("Disposed task resumed"); }
            catch (ObjectDisposedException) { checks++; }
        }
        // General auto control uses the same UnitWork, including tactical yields.
        for (ulong seed = 0; seed < 8; seed++)
        {
            var controlled = world with { AiRandomState = seed,
                Factions = world.Factions.Select(f => f.Id == world.ActiveFaction ? f with { Human = true,
                    PlayerAi = new() { AutoBattle = true, EndingTurn = true,
                        Queue = world.Units.Where(u => u.Owner == f.Id).Select(u => u.Id).ToArray() } } : f).ToArray() };
            var expected = PlayerAi.PlanStep(controlled, ai);
            byte[] before = WorldSave.Encode(controlled);
            using var task = new PlayerAi.StepWork(controlled, ai, PlanningInputOwnership.Detached);
            int slices = 0;
            while (!task.Advance())
            {
                Check(++slices < 1000, "Prepared player task did not terminate");
                Check(before.SequenceEqual(WorldSave.Encode(controlled)), "Player planning changed session or RNG");
            }
            Check(System.Text.Json.JsonSerializer.Serialize(task.Result) == System.Text.Json.JsonSerializer.Serialize(expected),
                "Prepared player decisions changed");
            Check(!task.Matches(controlled with { }, ai), "Player task accepted different source identity");
        }
        return checks;
    }
}
