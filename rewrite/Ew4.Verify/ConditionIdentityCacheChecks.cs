using Ew4.Core;
using Ew4.Legacy;

internal static class ConditionIdentityCacheChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message) { checks++; if (!value) throw new InvalidOperationException(message); }
        var world = WorldChecks.Example();
        world = world with { ScenarioPlayerFaction = world.Factions[0].Id };
        const string file = "ids.lua";
        IRuleScriptRuntime runtime = new ExtensionScriptRuntime(new Dictionary<string, string> { [file] = """
            function independent(ctx) return ctx.value == 1 end
            function units(ctx) return #ctx.unitIds == ctx.value end
            function factions(ctx) return #ctx.factionIds == ctx.value end
            function commanders(ctx) return #ctx.commanderIds == ctx.value end
            function rawids(ctx) return #rawget(ctx,'unitIds') == ctx.value end
            function pairsctx(ctx) local t=nil; for k,v in pairs(ctx) do if k=='unitIds' then t=v end end; return #t==ctx.value end
            function erase(ctx) ctx.unitIds=nil; return ctx.unitIds==nil end
            function replace(ctx) ctx.unitIds={'local'}; return #ctx.unitIds==1 and ctx.unitIds[1]=='local' end
            function mutate(ctx) ctx.unitIds[1]='local'; return ctx.unitIds[1]=='local' end
            """ });
        bool Test(string fn, long value, WorldState w) => runtime.TestScenarioCondition(file, fn, value, w, "test");
        using (runtime.BeginScenarioConditionBatch())
        using (var metrics = RuleMetrics.Begin())
        {
            Check(Test("independent", 1, world), "Independent identity condition initial value");
            var added = world with { Units = world.Units.Append(world.Units[0] with { Id = "additional" }).ToArray(),
                Factions = world.Factions.Append(world.Factions[0] with { Id = "extra-faction" }).ToArray(),
                Commanders = world.Commanders.Append(new() { Id = "extra-commander", Owner = world.Factions[0].Id }).ToArray() };
            Check(Test("independent", 1, added), "Unobserved identity changes altered a pure condition");
            Check(metrics.Counts().GetValueOrDefault("lua.execute.calls") == 1
                && metrics.Counts().GetValueOrDefault("lua.contextIdentityTablesCreated") == 0,
                "Unobserved identities rebuilt a VM or materialized tables");
            foreach (var (function, count) in new[] { ("units", world.Units.Count), ("factions", world.Factions.Count), ("commanders", world.Commanders.Count) })
            {
                Check(Test(function, count, world) && !Test(function, count, added), "Observed identity membership was not invalidated: " + function);
                Check(Test(function, count, world), "Original identity alternative was evicted: " + function);
            }
            var array = world.Units.ToArray();var mutable = world with { Units = array };
            Check(Test("units", array.Length, mutable), "Identity snapshot before mutation");
            long prior = metrics.Counts().GetValueOrDefault("lua.execute.calls");
            array[0] = array[0] with { Id = "changed-identity" };
            Check(Test("units", array.Length, mutable), "Count query changed after same-length identity mutation");
            Check(metrics.Counts().GetValueOrDefault("lua.execute.calls") == prior + 1, "Mutable identity array retained an old value proof");
            foreach (string fn in new[] { "rawids", "pairsctx" })
            {
                try
                {
                    runtime.Run(file, fn, new("scenario.condition", null, null, 1, world.Round, world.Units.Count,
                        world.ExtensionState, world, "test"), new(world.RandomState));
                }
                catch (RuleViolation expected)
                {
                    bool rejected = false;
                    try { Test(fn, world.Units.Count, world); } catch (RuleViolation actual) { rejected = actual.Code == expected.Code; }
                    Check(rejected, "Unsupported native observer changed rejection: " + fn);
                    continue;
                }
                Check(Test(fn, world.Units.Count, world) && !Test(fn, world.Units.Count, added), "Plain observer omitted identity dependency: " + fn);
            }
        }
        foreach (string fn in new[] { "erase", "replace", "mutate" })
        {
            bool plain = runtime.Run(file, fn, new("scenario.condition", null, null, 1, world.Round, 0,
                world.ExtensionState, world, "test"), new(world.RandomState)).Value != 0;
            using (runtime.BeginScenarioConditionBatch()) Check(Test(fn, 0, world) == plain, "Lazy context changed table write semantics: " + fn);
        }
        Check(world.Units[0].Id != "local", "Detached identity table mutated the world");
        return checks;
    }
}
