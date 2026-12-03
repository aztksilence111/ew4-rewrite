using Ew4.Core;
using Ew4.Legacy;

internal static class ConditionSchedulingChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string name) { checks++; if (!value) throw new Exception("Condition scheduling: " + name); }
        var world = WorldChecks.Example() with { Round = 1, Phase = TurnPhase.Active,
            ExtensionState = new Dictionary<string, long> { ["token"] = 1 } };
        const string file = "scheduling.lua";
        IRuleScriptRuntime Make() => new ExtensionScriptRuntime(new Dictionary<string, string> { [file] = """
            local calls=0
            function independent(ctx) calls=calls+1; return calls==1 and ctx.state.token==ctx.value end
            function phase(ctx) return ctx.phase=='Active' end
            function round(ctx) return ctx.round==ctx.value end
            function rawround(ctx) return rawget(ctx,'round')==ctx.value end
            function rawphase(ctx) return rawget(ctx,'phase')=='Active' end
            function pairphase(ctx) for k,v in pairs(ctx) do if k=='phase' then return v=='Active' end end; return false end
            function erase(ctx) ctx.round=nil; ctx.phase=nil; return ctx.round==nil and ctx.phase==nil end
            function replace(ctx) ctx.round=7; ctx.phase='local'; return ctx.round==7 and ctx.phase=='local' end
            function caught(ctx) return pcall(function() return rawget(ctx,'round') end) end
            function random(ctx) return ctx.random(1000000)==ctx.value end
            """ });
        var runtime = Make();
        var changed = world with { Round = 2, Phase = TurnPhase.RoundEvents };
        using (runtime.BeginScenarioConditionBatch())
        using (var metrics = RuleMetrics.Begin())
        {
            foreach (var next in new[] { world, changed, world with { Round = 99, Phase = TurnPhase.StartFaction } })
                Check(runtime.TestScenarioCondition(file, "independent", 1, next, "test"), "independent result and fresh globals");
            Check(metrics.Counts().GetValueOrDefault("lua.execute.calls") == 1, "unread scheduling fields avoid loading and initialization");
            foreach (string fn in new[] { "phase", "round" })
            {
                long before = metrics.Counts().GetValueOrDefault("lua.execute.calls");
                Check(runtime.TestScenarioCondition(file, fn, 1, world, "test"), "observed initial " + fn);
                Check(!runtime.TestScenarioCondition(file, fn, 1, changed, "test"), "observed change invalidates " + fn);
                Check(runtime.TestScenarioCondition(file, fn, 1, world, "test"), "original alternative " + fn);
                Check(metrics.Counts().GetValueOrDefault("lua.execute.calls") == before + 2, "exact scheduling alternatives " + fn);
            }
        }
        foreach (string fn in new[] { "rawround", "rawphase", "pairphase", "erase", "replace", "caught" })
        {
            runtime = Make();
            using var batch = runtime.BeginScenarioConditionBatch();
            foreach (var next in new[] { world, changed, world })
            {
                var context = new RuleScriptContext("scenario.condition", null, null, 1, next.Round, 1,
                    next.ExtensionState, next, "test");
                double reference = 0;
                RuleViolation? rejectedReference = null;
                try { reference = runtime.Run(file, fn, context, new(next.RandomState)).Value; }
                catch (RuleViolation error) { rejectedReference = error; }
                if (rejectedReference != null)
                {
                    bool rejected = false;
                    try { runtime.TestScenarioCondition(file, fn, 1, next, "test"); }
                    catch (RuleViolation actual) { rejected = actual.Code == rejectedReference.Code; }
                    Check(rejected, "native rejection preserved " + fn);
                }
                else Check(runtime.TestScenarioCondition(file, fn, 1, next, "test") == (reference != 0),
                    "plain/native/writes equivalence " + fn);
            }
        }
        runtime = Make();
        using (runtime.BeginScenarioConditionBatch())
        using (var metrics = RuleMetrics.Begin())
        {
            for (int value = 1; value <= 1030; value++)
                Check(runtime.TestScenarioCondition(file, "independent", value, world, "test") == (value == 1),
                    "bounded cache pressure value " + value);
            long before = metrics.Counts().GetValueOrDefault("lua.execute.calls");
            Check(!runtime.TestScenarioCondition(file, "independent", 1030, world, "test"), "latest proof after capacity");
            Check(metrics.Counts().GetValueOrDefault("lua.execute.calls") == before
                && metrics.Counts().GetValueOrDefault("lua.conditionCacheEvictedKeys") > 0,
                "cache continues accepting bounded proofs after pressure");
            Check(runtime.TestScenarioCondition(file, "independent", 1, world, "test"), "evicted proof recomputes with fresh globals");
            Check(metrics.Counts().GetValueOrDefault("lua.execute.calls") == before + 1, "oldest proof evicted under bounded pressure");
            var otherContext = world with { ScenarioPlayerFaction = world.ScenarioPlayerFaction == null ? world.Factions[0].Id : null };
            using (runtime.BeginScenarioConditionBatch())
                Check(runtime.TestScenarioCondition(file, "independent", 1, otherContext, "test"), "nested new context after capacity");
            Check(metrics.Counts().GetValueOrDefault("lua.conditionCacheEvictedContexts") > 0, "cold context reclaimed at capacity");
            Check(!runtime.TestScenarioCondition(file, "independent", 1030, world, "test"), "outer context safely reconstructed after eviction");
        }
        runtime = Make();
        using (runtime.BeginScenarioConditionBatch())
        using (var metrics = RuleMetrics.Begin())
        {
            long roll = new Ew4Random(world.RandomState).Next(1000000);
            Check(runtime.TestScenarioCondition(file, "random", roll, world, "test"), "private RNG matches original");
            Check(runtime.TestScenarioCondition(file, "random", roll, world, "test"), "private RNG starts fresh");
            Check(metrics.Counts().GetValueOrDefault("lua.execute.calls") == 2, "random remains uncacheable");
        }
        return checks;
    }
}
