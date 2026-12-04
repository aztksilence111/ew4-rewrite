using System.Text.Json;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Persistence;

internal static class RuntimeTransactionChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool pass, string message) { checks++; if (!pass) throw new InvalidOperationException(message); }
        var source = WorldChecks.Example();
        var preparedEvents = PreparedScenarioContent.Prepare([new ScriptedScenarioEvent { Id = "static" }]);
        Check(((ScenarioEventCatalog)preparedEvents).SupportsPlanningQueries == true, "Prepared content did not inherit its adapter capability");
        var unknown = new ScriptedScenarioEvent { Id = "native", Effects = [new ScenarioEffect { Type = "commander_assign", Unit = "x", Commander = "y",
            CommanderTemplate = new() { Definition = new() { Id = "general" }, Extensions = new(new Dictionary<string, ExtensionSkill>(), new UnknownRuntime()) } }] };
        var unknownCatalog = ScenarioEventCatalog.Copy([unknown]);
        Check(((ScenarioEventCatalog)unknownCatalog).SupportsPlanningQueries == null, "Unowned payload acquired a static adapter proof");
        Check(!PlanningScope.CanQueryWorld(source with { ScenarioEvents = unknownCatalog }), "Unknown native adapter bypassed fallback");
        var after = source with {
            Units = [source.Units[0] with { Cell = 1 }, source.Units[1] with { Id = "reinforced" }],
            ExtensionState = new Dictionary<string, long> { ["scenario/test"] = 2 },
            TriggeredScenarioEvents = ["change"],
            Cells = source.Cells.Select((c, i) => i == 0 ? c with { Owner = c.Owner == "loser" ? "winner" : "loser" } : c).ToArray() };
        using (var request = new WorldExecutionContext())
        {
            var facts = WorldExecutionContext.Compare(source, after);
            Check(facts.AddedUnits.SequenceEqual(["reinforced"]), "Added unit order changed");
            Check(facts.RemovedUnits.SequenceEqual([source.Units[1].Id]), "Removed unit set changed");
            Check(facts.UpdatedUnits.SequenceEqual(after.Units.Select(u => u.Id)), "Moved/recruited units missing");
            Check(facts.Cells.SequenceEqual([0]), "Cell transition is not the actual value change");
            Check(facts.StateKeys.SequenceEqual(["scenario/test"]) && facts.Events, "Counter/event transition missing");
            Check(ReferenceEquals(facts, WorldExecutionContext.Compare(source, after)), "Consumers did not share transition facts");
            using (PlanningScope.Suspend()) { }
            Check(!ReferenceEquals(facts, WorldExecutionContext.Compare(source, after)), "Unknown callback retained a transition proof");
        }
        // A cancelled reverse search returns its pooled storage; nested searches
        // and resumed searches must produce the same settled distances.
        var map = new HexMap(64, 64);
        var cells = Enumerable.Range(0, map.Count).Select(i => new MovementCell { TerrainCost = i % 5 + 1 }).ToArray();
        var actor = new MovementActor { Category = "infantry", Camp = "test", FullBudget = 6, Remaining = 6 };
        var rules = new MovementRules();
        var full = Movement.DistancesTo(map, cells, [4095], actor, rules);
        int[] landings = [0, 1, 2, 15, 34];
        using (var work = new Movement.AdvanceSearch(map, cells, [4095], actor, rules, 0, landings))
        {
            int slices = 0;
            while (!work.Advance()) { Check(++slices < 200, "Search did not resume"); }
            Check(slices > 1, "Large reverse search did not yield");
            Check(work.Result.All(p => full[p.Key] == p.Value) && work.Result.ContainsKey(0), "Resumable reverse search changed settled distances");
        }
        using (var cancelled = new Movement.AdvanceSearch(map, cells, [4095], actor, rules, 0, landings))
        { cancelled.Advance(); cancelled.Dispose(); cancelled.Dispose(); }
        var ai = new WorldAiRules { Tactics = LegacyAiTactics.Rules(), ExperienceLevels = new Dictionary<string, int> { ["0"] = 0 } };
        foreach (string policy in new[] { "aggressive", "cautious", "hold", "retreat" })
        {
            var fixture = WorldChecks.Example();
            var unit = fixture.Units.First(u => u.Owner == fixture.ActiveFaction);
            var world = fixture with { Units = fixture.Units.Select(u => u with {
                Combatant = u.Combatant with { Profile = u.Combatant.Profile with { Grade = "0" } },
                PlayerControl = u.Id == unit.Id ? new(u.Owner, policy, 2) : null }).ToArray(),
                Factions = fixture.Factions.Select(f => f.Id == fixture.ActiveFaction ? f with { Human = true,
                    PlayerAi = new() { Enabled = true, EndingTurn = true, Queue = [unit.Id] } } : f).ToArray() };
            byte[] bytes = WorldSave.Encode(world);
            var expected = PlayerAi.PlanStep(world, ai);
            using var work = new PlayerAi.StepWork(world, ai, PlanningInputOwnership.Detached);
            int slices = 0;
            while (!work.Advance())
            {
                Check(++slices < 100, "Goal planning did not finish");
                Check(bytes.SequenceEqual(WorldSave.Encode(world)), "Partial goal plan changed durable world/RNG");
            }
            Check(JsonSerializer.Serialize(expected) == JsonSerializer.Serialize(work.Result), "Goal policy changed when split");
        }
        var runtime = new ExtensionScriptRuntime(new Dictionary<string, string> { ["rewrite/test.lua"] = "function check(ctx) return 1 end" });
        using (var metrics = RuleMetrics.Begin())
        {
            runtime.ValidateHandler("rewrite/test.lua", "check");runtime.ValidateHandler("rewrite/test.lua", "check");
            Check(metrics.Counts().GetValueOrDefault("content.lua.handlerValidationReuse") == 1, "Successful handler validation not reused");
        }
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try { runtime.ValidateHandler("rewrite/test.lua", "missing");throw new InvalidOperationException("Missing handler accepted"); }
            catch (RuleViolation) { checks++; }
        }
        return checks;
    }
    private sealed class UnknownRuntime : IRuleScriptRuntime
    {
        public RuleScriptResult Run(string file, string function, RuleScriptContext context, Ew4Random random) => new(context.Value);
    }
}
