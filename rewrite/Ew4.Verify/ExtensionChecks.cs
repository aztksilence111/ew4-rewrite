using System.Text;
using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Persistence;

internal static class ExtensionChecks
{
    public static int Run(string root)
    {
        int checks = 0;
        void Check(bool pass, string label) { if (!pass) throw new Exception("Extension: " + label); checks++; }
        void Reject(Action action, string label)
        {
            try { action(); } catch (Exception e) when (e is RuleViolation or JsonException) { checks++; return; }
            throw new Exception("Extension accepted " + label);
        }
        var chunkSources = new Dictionary<string, string> { ["fresh.lua"] =
            "global=(global or 0)+1; local count=0; function fresh(ctx) count=count+1; return global*100+count end" };
        var chunkRuntime = new ExtensionScriptRuntime(chunkSources);
        var chunkContext = new RuleScriptContext("test", null, null, 1, 1, 0, new Dictionary<string, long>());
        double Fresh() => chunkRuntime.Run("fresh.lua", "fresh", chunkContext, new(1)).Value;
        Check(Fresh() == 101 && Fresh() == 101, "compiled instructions preserve fresh globals and closures for every call");
        using (var metrics = RuleMetrics.Begin())
        {
            using (RuleMetrics.Attribute("scenario")) Check(Fresh() == 101, "Lua sampling preserves fresh globals and closures");
            var counts = metrics.Counts();
            Check(new[] { "lua.execute", "lua.execute.from.scenario", "lua.newScript", "lua.context", "lua.load", "lua.initialize", "lua.run" }
                .All(name => counts.GetValueOrDefault(name + ".calls") == 1), "Lua invocation partitions creation, context, load, initialization and handler");
        }
        chunkSources["fresh.lua"] = "function fresh(ctx) return 999 end";
        Check(Fresh() == 101, "compiled source is owned by the runtime after construction");
        var deepRuntime = new ExtensionScriptRuntime(new Dictionary<string, string> { ["deep.lua"] =
            "function depth(ctx) local function f(n) if n==0 then return 1 end local x=f(n-1) return x+1 end return f(ctx.value) end" });
        Check(deepRuntime.Run("deep.lua", "depth", chunkContext with { Value = 600 }, new(1)).Value == 601,
            "deep Lua calls preserve locals and return values across stack growth");
        var parallelFresh = new double[8];
        Parallel.For(0, parallelFresh.Length, i => parallelFresh[i] = Fresh());
        Check(parallelFresh.All(value => value == 101), "parallel Lua calls retain fresh globals, closures and private stacks");
        Check(deepRuntime.Run("deep.lua", "depth", chunkContext with { Value = 900 }, new(1)).Value == 901,
            "subsequent VM growth retains independent call frames");
        var initializationLoop = new ExtensionScriptRuntime(new Dictionary<string, string> { ["loop.lua"] = "while true do end" });
        Reject(() => initializationLoop.Run("loop.lua", "missing", chunkContext, new(1)), "compiled top-level instruction budget");
        var assets = Path.Combine(root, "rewrite/data/original");
        var overrides = new Dictionary<string, byte[]>();
        byte[] Read(string p) => overrides.TryGetValue(p, out var data) ? data : File.ReadAllBytes(p.StartsWith("data/", StringComparison.Ordinal)
            ? Path.Combine(root, "rewrite/data/legacy", p[5..]) : Path.Combine(root, "rewrite/data", p));
        void Put(string path, object value) => overrides[path] = JsonSerializer.SerializeToUtf8Bytes(value, ExtensionLoader.Json);
        var builtin = new ClientContent(Read, ["conquest1.btl"]);
        var original = builtin.Start("conquest1", "fra");
        var originalWorld = original.Session.World;
        var conditionWorld = originalWorld with { ScenarioPlayerFaction = original.Session.PlayerFaction,
            ExtensionState = new Dictionary<string, long> { ["token"] = 1 } };
        var conditionSources = new Dictionary<string, string>
        {
            ["conditions.lua"] = """
                function scalar(ctx) return ctx.state.token == ctx.value and ctx.round == 1 end
                function moved(ctx) return ctx.unit(ctx.unitIds[1]).cell == ctx.value end
                function seeded(ctx) return ctx.random(32768) == ctx.value end
                function invalid(ctx) return {} end
                function cell_read(ctx) return ctx.cell(ctx.value).owner == ctx.playerFaction end
                function faction_read(ctx) local f=ctx.faction(ctx.playerFaction); return f.money == ctx.value end
                function commander_read(ctx) local c=ctx.commander('cache.general'); return c ~= nil and c.rank == ctx.value end
                function tagged(ctx) return ctx.unit(ctx.unitIds[1]).has_tag('cache.tag') end
                function cell_camp(ctx) return ctx.cell(ctx.value).camp == ctx.playerCamp end
                """
        };
        IRuleScriptRuntime conditionRuntime = new ExtensionScriptRuntime(conditionSources);
        bool TestCondition(string function, long value, WorldState world) =>
            conditionRuntime.TestScenarioCondition("conditions.lua", function, value, world, "test");

        using (conditionRuntime.BeginScenarioConditionBatch())
        {
            Check(TestCondition("scalar", 1, conditionWorld), "scenario condition accepts original input");
            Check(TestCondition("scalar", 1, conditionWorld.Copy()), "scenario condition accepts an equivalent snapshot");
            Check(!TestCondition("scalar", 2, conditionWorld), "scenario condition respects argument changes");
            Check(!TestCondition("scalar", 1, conditionWorld with { Round = 2 }), "scenario condition respects round changes");
            Check(!TestCondition("scalar", 1, conditionWorld with { ExtensionState = new Dictionary<string, long> { ["token"] = 2 } }),
                "scenario condition respects counter changes");
            var first = conditionWorld.Units[0];
            var moved = conditionWorld with { Units = [first with { Cell = first.Cell + 1 }, .. conditionWorld.Units.Skip(1)] };
            Check(TestCondition("moved", first.Cell, conditionWorld) && !TestCondition("moved", first.Cell, moved),
                "scenario condition that reads the world is evaluated again");
            var seedWorld = conditionWorld with { RandomState = 1 };
            var otherSeed = seedWorld with { RandomState = 2 };
            int roll = new Ew4Random(seedWorld.RandomState).Next(32768);
            Check(TestCondition("seeded", roll, seedWorld) && !TestCondition("seeded", roll, otherSeed),
                "scenario condition that draws randomness is evaluated again");
            Reject(() => TestCondition("invalid", 0, conditionWorld), "invalid batched scenario condition");
        }
        var player = conditionWorld.ScenarioPlayerFaction!;
        conditionRuntime = new ExtensionScriptRuntime(conditionSources);
        using (conditionRuntime.BeginScenarioConditionBatch())
        using (var metrics = RuleMetrics.Begin())
        {
            Check(TestCondition("scalar", 1, conditionWorld), "first original context result");
            var counters = new Dictionary<string, long> { ["token"] = 2 };
            var alternate = conditionWorld with { ExtensionState = counters };
            Check(!TestCondition("scalar", 1, alternate), "alternate context result");
            Check(TestCondition("scalar", 1, conditionWorld), "original context survives candidate counters");
            Check(!TestCondition("scalar", 1, alternate), "alternate context survives original world");
            Check(metrics.Counts().GetValueOrDefault("lua.execute.calls") == 2
                && metrics.Counts().GetValueOrDefault("lua.conditionCacheHits") == 2,
                "context alternatives avoid repeated Lua initialization");
            counters["token"] = 1;
            Check(TestCondition("scalar", 1, alternate), "same counter dictionary mutation rechecks snapshot");
            for (int i = 3; i < 25; i++)
                Check(!TestCondition("scalar", 1, conditionWorld with { Round = i }), "bounded context eviction preserves values");
            Check(TestCondition("scalar", 1, conditionWorld), "evicted original context is evaluated correctly");
        }
        int ownCell = Enumerable.Range(0, conditionWorld.Cells.Count).First(i => conditionWorld.Cells[i].Owner == player);
        conditionRuntime = new ExtensionScriptRuntime(conditionSources);
        using (conditionRuntime.BeginScenarioConditionBatch())
        using (var metrics = RuleMetrics.Begin())
        {
            var changedCells = conditionWorld.Cells.ToArray();
            changedCells[ownCell] = changedCells[ownCell] with { Owner = null };
            var alternate = conditionWorld with { Cells = changedCells };
            Check(TestCondition("cell_read", ownCell, conditionWorld) && !TestCondition("cell_read", ownCell, alternate),
                "different candidate dependencies produce different values");
            Check(TestCondition("cell_read", ownCell, conditionWorld) && !TestCondition("cell_read", ownCell, alternate),
                "both dependency alternatives remain valid");
            Check(metrics.Counts().GetValueOrDefault("lua.execute.calls") == 2
                && metrics.Counts().GetValueOrDefault("lua.conditionCacheHits") == 2,
                "dependency alternatives avoid repeated Lua initialization");
            changedCells[ownCell] = conditionWorld.Cells[ownCell];
            Check(TestCondition("cell_read", ownCell, alternate), "same cell array mutation checks captured dependency");
        }
        conditionRuntime = new ExtensionScriptRuntime(conditionSources);
        using (conditionRuntime.BeginScenarioConditionBatch())
        using (var metrics = RuleMetrics.Begin())
        {
            Check(TestCondition("cell_read", ownCell, conditionWorld), "snapshot cell read");
            using (conditionRuntime.BeginScenarioConditionBatch())
                Check(TestCondition("cell_read", ownCell, conditionWorld.Copy()), "nested batch shares matching dependencies");
            Check(metrics.Counts().GetValueOrDefault("lua.conditionCacheHits") == 1, "pure cell read reuses interpreter result");
            var changed = conditionWorld with { Cells = conditionWorld.Cells.Select((cell, i) => i == ownCell ? cell with { Owner = null } : cell).ToArray() };
            Check(!TestCondition("cell_read", ownCell, changed), "cell dependency invalidates changed owner");
            long money = conditionWorld.Factions.Single(f => f.Id == player).Resources.Money;
            Check(TestCondition("faction_read", money, conditionWorld), "snapshot faction read");
            var factions = conditionWorld.Factions.ToArray();
            var mutable = conditionWorld with { Factions = factions };
            Check(TestCondition("faction_read", money, mutable), "equivalent faction scalar values reuse");
            int at = Array.FindIndex(factions, f => f.Id == player);
            factions[at] = factions[at] with { Resources = factions[at].Resources with { Money = money + 1 } };
            Check(!TestCondition("faction_read", money, mutable), "same world identity cannot hide changed faction array");
            Check(!TestCondition("commander_read", 0, conditionWorld), "absent commander dependency");
            var added = conditionWorld with { Commanders = conditionWorld.Commanders.Append(new() { Id = "cache.general", Owner = player }).ToArray() };
            Check(TestCondition("commander_read", 0, added), "new commander invalidates nil read");
            var counters = new Dictionary<string, long> { ["token"] = 1 };
            mutable = conditionWorld with { ExtensionState = counters };
            Check(TestCondition("scalar", 1, mutable), "mutable caller counter before change");
            counters["token"] = 2;
            Check(!TestCondition("scalar", 1, mutable), "same dictionary identity cannot hide changed scalar input");
            var mover = conditionWorld.Units[0];
            long executions = metrics.Counts().GetValueOrDefault("lua.execute.calls");
            Check(TestCondition("moved", mover.Cell, conditionWorld) && TestCondition("moved", mover.Cell, conditionWorld.Copy()),
                "unit value dependency reuses equivalent snapshots");
            Check(metrics.Counts().GetValueOrDefault("lua.execute.calls") == executions + 1, "unit read avoids a repeated interpreter");
            var traits = new List<string>();
            var taggedWorld = conditionWorld with { Units = [mover with { Combatant = mover.Combatant with {
                Profile = mover.Combatant.Profile with { Traits = traits } } }, .. conditionWorld.Units.Skip(1)] };
            Check(!TestCondition("tagged", 0, taggedWorld), "tag callback initial value");
            traits.Add("cache.tag");
            Check(TestCondition("tagged", 0, taggedWorld), "nested tag callback disables caching across mutable traits");
            Check(!TestCondition("cell_camp", ownCell, conditionWorld), "cell camp initial value");
            var changedCamp = conditionWorld with { Factions = conditionWorld.Factions.Select(f => f.Id == player ? f with { Camp = "test" } : f).ToArray() };
            Check(TestCondition("cell_camp", ownCell, changedCamp), "cell read tracks owner camp changes without replacing cell");
        }
        conditionRuntime = new ExtensionScriptRuntime(conditionSources);
        using (var metrics = RuleMetrics.Begin())
        {
            using (conditionRuntime.BeginScenarioConditionBatch())
                Check(TestCondition("cell_read", ownCell, conditionWorld), "first request reads condition input");
            using (conditionRuntime.BeginScenarioConditionBatch())
                Check(TestCondition("cell_read", ownCell, conditionWorld.Copy()), "later request reuses matching input values");
            Check(metrics.Counts().GetValueOrDefault("lua.execute.calls") == 1
                && metrics.Counts().GetValueOrDefault("lua.conditionCacheHits") == 1,
                "pure condition proof survives request boundary without interpreter reuse");
            var cells = conditionWorld.Cells.ToArray();
            cells[ownCell] = cells[ownCell] with { Owner = null };
            var mutable = conditionWorld with { Cells = cells };
            using (conditionRuntime.BeginScenarioConditionBatch())
                Check(!TestCondition("cell_read", ownCell, mutable), "changed dependency invalidates between requests at same revision");
            cells[ownCell] = conditionWorld.Cells[ownCell];
            using (conditionRuntime.BeginScenarioConditionBatch())
                Check(TestCondition("cell_read", ownCell, mutable), "in-place dependency restoration compares owned values");
            IRuleScriptRuntime otherRuntime = new ExtensionScriptRuntime(new Dictionary<string, string> {
                ["conditions.lua"] = "function cell_read(ctx) return false end" });
            using (otherRuntime.BeginScenarioConditionBatch())
                Check(!otherRuntime.TestScenarioCondition("conditions.lua", "cell_read", ownCell, conditionWorld, "test"),
                    "different runtime bytecode cannot reuse another runtime's proofs");
        }
        IRuleScriptRuntime stateRuntime = new ExtensionScriptRuntime(new Dictionary<string, string> {
            ["states.lua"] = """
                function read(ctx) return ctx.state.token == ctx.value end
                function erase(ctx) ctx.state.token=nil; return ctx.state.token == nil end
                function write(ctx) ctx.state.token=7; return ctx.state.token == 7 end
                function iterate(ctx) local n=0; for k,v in pairs(ctx.state) do n=n+v end; return n==ctx.value end
                function raw(ctx) return rawget(ctx.state,'token') == ctx.value end
                function length(ctx) ctx.state[1]=7; return #ctx.state==1 end
                function insert(ctx) table.insert(ctx.state,7); return ctx.state[1]==7 end
                function caught(ctx) return pcall(function() return rawget(ctx.state,'token') end) end
                function saved(ctx) return {value=1,state=ctx.state} end
                """ });
        using (stateRuntime.BeginScenarioConditionBatch())
        using (var metrics = RuleMetrics.Begin())
        {
            Check(stateRuntime.TestScenarioCondition("states.lua", "read", 1, conditionWorld, "test"), "tracked state first value");
            var unrelated = conditionWorld with { ExtensionState = new Dictionary<string, long> { ["token"] = 1, ["unrelated"] = 9 } };
            Check(stateRuntime.TestScenarioCondition("states.lua", "read", 1, unrelated, "test"), "unread state key does not invalidate condition");
            Check(metrics.Counts().GetValueOrDefault("lua.execute.calls") == 1, "only read state keys invalidate Lua results");
        }
        foreach (string function in new[] { "erase", "write", "iterate", "raw", "length", "insert", "caught", "saved" })
        {
            double reference;
            try { reference = stateRuntime.Run("states.lua", function, new("scenario.condition", null, null, 1,
                conditionWorld.Round, 1, conditionWorld.ExtensionState, conditionWorld, "test"), new(1)).Value; }
            catch (RuleViolation expected)
            {
                using var batch = stateRuntime.BeginScenarioConditionBatch();
                try { stateRuntime.TestScenarioCondition("states.lua", function, 1, conditionWorld, "test");
                    throw new Exception("Tracked state accepted unsupported observer: " + function); }
                catch (RuleViolation actual) { Check(actual.Code == expected.Code, "plain/tracked observer rejection: " + function); }
                continue;
            }
            using (stateRuntime.BeginScenarioConditionBatch())
                Check(stateRuntime.TestScenarioCondition("states.lua", function, 1, conditionWorld, "test") == (reference != 0),
                    "tracked/plain state table equivalence: " + function);
        }
        Check(conditionWorld.ExtensionState["token"] == 1, "state table writes never mutate the world dictionary");
        IRuleScriptRuntime countryRuntime = new ExtensionScriptRuntime(new Dictionary<string, string> {
            ["countries.lua"] = """
                function independent(ctx) return ctx.state.token == ctx.value end
                function active(ctx) return ctx.activeFaction == ctx.playerFaction end
                function phase(ctx) return ctx.phase=='Active' and ctx.activeFaction==ctx.playerFaction end
                function erase(ctx) ctx.activeFaction=nil; return ctx.activeFaction == nil end
                function write(ctx) ctx.activeFaction='local'; return ctx.activeFaction == 'local' end
                function raw(ctx) return rawget(ctx,'activeFaction') == ctx.playerFaction end
                function iterate(ctx) for k,v in pairs(ctx) do if k=='activeFaction' then return v==ctx.playerFaction end end; return false end
                function metatable(ctx) return getmetatable(ctx)==nil end
                function caught(ctx) return pcall(function() return rawget(ctx,'activeFaction') end) end
                function length(ctx) ctx[1]=7; return #ctx==1 end
                function identity(ctx) return ctx end
                function saved(ctx) return {value=1,state=ctx} end
                """ });
        var nextCountry = conditionWorld with { ActiveFaction = conditionWorld.Factions.First(f => f.Id != conditionWorld.ActiveFaction).Id };
        foreach (var phase in Enum.GetValues<TurnPhase>())
        {
            var phaseWorld = conditionWorld with { Phase = phase };
            bool expected = phase == TurnPhase.Active && phaseWorld.ActiveFaction == phaseWorld.ScenarioPlayerFaction;
            Check(countryRuntime.Run("countries.lua", "phase", new("scenario.condition", null, null, 1,
                phaseWorld.Round, 0, phaseWorld.ExtensionState, phaseWorld, "test"), new(phaseWorld.RandomState)).Value == (expected ? 1 : 0),
                "plain Lua receives the actual phase: " + phase);
        }
        using (countryRuntime.BeginScenarioConditionBatch())
        foreach (var phase in new[] { TurnPhase.Active, TurnPhase.RoundEvents, TurnPhase.StartFaction, TurnPhase.Active })
        {
            var phaseWorld = conditionWorld with { Phase = phase };
            Check(countryRuntime.TestScenarioCondition("countries.lua", "phase", 0, phaseWorld, "test")
                == (phase == TurnPhase.Active && phaseWorld.ActiveFaction == phaseWorld.ScenarioPlayerFaction),
                "cached Lua phase transitions preserve story gates: " + phase);
        }
        using (countryRuntime.BeginScenarioConditionBatch())
        using (var metrics = RuleMetrics.Begin())
        {
            Check(countryRuntime.TestScenarioCondition("countries.lua", "independent", 1, conditionWorld, "test")
                && countryRuntime.TestScenarioCondition("countries.lua", "independent", 1, nextCountry, "test"),
                "unread active country preserves the condition result");
            Check(metrics.Counts().GetValueOrDefault("lua.execute.calls") == 1
                && metrics.Counts().GetValueOrDefault("lua.conditionCacheHits") == 1,
                "country transition does not reload country-independent Lua");
            Check(countryRuntime.TestScenarioCondition("countries.lua", "active", 1, conditionWorld, "test")
                && !countryRuntime.TestScenarioCondition("countries.lua", "active", 1, nextCountry, "test"),
                "observed active country invalidates its result");
        }
        foreach (string function in new[] { "erase", "write", "raw", "iterate", "metatable", "caught", "length", "identity", "saved" })
        foreach (var countryWorld in new[] { conditionWorld, nextCountry })
        {
            double reference;
            try { reference = countryRuntime.Run("countries.lua", function, new("scenario.condition", null, null, 1,
                countryWorld.Round, 1, countryWorld.ExtensionState, countryWorld, "test"), new(1)).Value; }
            catch (RuleViolation expected)
            {
                using var batch = countryRuntime.BeginScenarioConditionBatch();
                try { countryRuntime.TestScenarioCondition("countries.lua", function, 1, countryWorld, "test");
                    throw new Exception("Tracked context accepted unsupported observer: " + function); }
                catch (RuleViolation actual) { Check(actual.Code == expected.Code, "plain/tracked context rejection: " + function); }
                continue;
            }
            using (countryRuntime.BeginScenarioConditionBatch())
                Check(countryRuntime.TestScenarioCondition("countries.lua", function, 1, countryWorld, "test") == (reference != 0),
                    "tracked/plain context table equivalence: " + function);
        }
        var source = originalWorld.Units.First(u => u.Owner == originalWorld.ActiveFaction && u.Combatant.Profile.Category != "fort");
        var commander = builtin.Catalogs.Runtime.Commanders.Values.First().Definition;
        Put("rewrite/extension.json", new { schema = 1, apiVersion = 1, skills = new[] { "rewrite/definitions/skills.json" },
            traits = new[] { "rewrite/definitions/traits.json" }, unitBindings = "rewrite/definitions/unit-bindings.json",
            commanderBindings = "rewrite/definitions/commander-bindings.json", victoryRules = "rewrite/definitions/victory-rules.json",
            presentation = "rewrite/presentation/unit-info.json", scripts = new[] { "rewrite/scripts/test.lua" } });
        var boost = new ExtensionSkill { Id = "test.damage", NameKey = "Damage", Effects = [new() { Value = 2 }] };
        var scripted = new ExtensionSkill { Id = "test.lua", NameKey = "Script", Effects = [new() { Script = "rewrite/scripts/test.lua", Function = "boost" }] };
        var healing = new ExtensionSkill { Id = "test.heal", NameKey = "Heal", Kind = "active", Cooldown = 2, EndsAction = false,
            Cost = new(3, 2, 1), Effects = [new() { Event = "skill.activate", Operation = "heal", Script = "rewrite/scripts/test.lua", Function = "heal" }] };
        var income = new ExtensionSkill { Id = "test.income", NameKey = "Income", Effects = [new() { Event = "turn.start", Operation = "money", Value = 7 }] };
        Put("rewrite/definitions/skills.json", new[] { boost, scripted, healing, income });
        Put("rewrite/definitions/traits.json", new[] { new ExtensionSkill { Id = "test.armored", Kind = "tag" } });
        var slots = new[] { new SkillSlot(healing.Id, "heal", 2), new SkillSlot(boost.Id, "boost"), new SkillSlot(scripted.Id, "script"), new SkillSlot(income.Id, "income") };
        Put("rewrite/definitions/unit-bindings.json", new[] { new ExtensionBinding(source.Combatant.Profile.Id, "append", slots, ["test.armored"]) });
        Put("rewrite/definitions/commander-bindings.json", new[] { new ExtensionBinding(commander.Id, "replace",
            Enumerable.Range(0, 7).Select(i => new SkillSlot(boost.Id, "commander." + i, i + 1, 6 - i, 0, i * 24)).ToArray()) });
        Put("rewrite/definitions/victory-rules.json", new Dictionary<string, ExtensionVictoryRules> { ["conquest1"] = new() {
            Win = new() { Type = "round_reached", Round = 3 }, Lose = new() { Type = "round_reached", Round = 4 } } });
        Put("rewrite/presentation/unit-info.json", new Dictionary<string, ExtensionLayout> { ["commander"] = new("positioned"), ["unit"] = new("grid", 2) });
        overrides["rewrite/scripts/test.lua"] = Encoding.UTF8.GetBytes("function boost(ctx) return 1.5 end\nfunction heal(ctx) return {value=9,state={uses=(ctx.state.uses or 0)+1}} end\nfunction spin(ctx) while true do end end\nfunction broken(ctx) error('test') end\nfunction random_value(ctx) return ctx:random(100)+1 end");
        var content = new ClientContent(Read, ["conquest1.btl"]); var started = content.Start("conquest1", "fra"); var world = started.Session.World;
        var unit = world.Units.Single(u => u.Id == source.Id);
        Check(content.Catalogs.Runtime.Commanders.Values.Single(c => c.Definition.Id == commander.Id).Definition.Skills.Count == 7, "unlimited commander skills");
        Check(unit.Combatant.Profile.SkillSlots.Count == 4 && unit.Combatant.Profile.HasTrait("test.armored"), "unit skill and trait binding");
        Check(world.ContentRevision != originalWorld.ContentRevision, "extension fingerprint binds save");
        Check(started.Rules.Ai.Movement.Extensions == content.Extensions.Bus, "AI uses shared extensions");
        var bus = content.Extensions.Bus;
        Check(bus.Modify("combat.modify_damage", "damage_multiplier", 10, unit.Combatant, unit.Combatant, new(1)) == 30, "declarative and Lua multipliers");
        var runtime = bus.Scripts!; var ctx = new RuleScriptContext("test", unit.Combatant, unit.Combatant, 1, 1, 1, new Dictionary<string, long>());
        var aRandom = new Ew4Random(42); var bRandom = new Ew4Random(42);
        Check(runtime.Run("rewrite/scripts/test.lua", "random_value", ctx, aRandom).Value == runtime.Run("rewrite/scripts/test.lua", "random_value", ctx, bRandom).Value
            && aRandom.State == bRandom.State, "deterministic script RNG");
        Reject(() => runtime.Run("rewrite/scripts/test.lua", "spin", ctx, new(1)), "infinite loop");
        Reject(() => runtime.Run("rewrite/scripts/test.lua", "broken", ctx, new(1)), "script exception");
        Reject(() => runtime.Run("rewrite/scripts/test.lua", "missing", ctx, new(1)), "missing function");
        world = world with { Units = world.Units.Select(u => u.Id == unit.Id ? u with { Acted = false, Combatant = u.Combatant with { Health = Math.Max(1, u.Combatant.Health - 15) } } : u).ToArray() };
        var before = world.Units.Single(u => u.Id == unit.Id);
        var funds = world.Factions.Single(f => f.Id == unit.Owner).Resources;
        var change = WorldSkillActions.Execute(world, world.Revision, unit.Id, "heal", null, bus, started.Rules.Movement);
        Check(change.State.Units.Single(u => u.Id == unit.Id).Combatant.Health == Math.Min(before.Combatant.Profile.MaxHealth, before.Combatant.Health + 9), "active skill heals");
        Check(change.Notices.Count(n => n.Kind == "unit.healed" && n.Subject == unit.Id && n.Value == 9) == 1,
            "actual extension healing emits one positive health delta");
        Check(!RuleEventBus.ChangeNotices(change.State, change.State).Any(n => n.Kind == "unit.healed"), "unchanged health emits no healing cue");
        Check(change.State.Factions.Single(f => f.Id == unit.Owner).Resources == new Resources(funds.Money - 3, funds.Industry - 2, funds.Food - 1), "active skill exact cost");
        Check(change.State.ExtensionState[unit.Id + "/heal/uses"] == 1 && change.State.ExtensionState[unit.Id + "/heal/ready"] == world.Round + 2, "instance state and cooldown");
        Reject(() => WorldSkillActions.Execute(change.State, change.State.Revision, unit.Id, "heal", null, bus, started.Rules.Movement), "cooldown repeated action");
        Reject(() => WorldSkillActions.Execute(world, world.Revision + 1, unit.Id, "heal", null, bus, started.Rules.Movement), "stale revision");
        var saved = WorldSave.Decode(WorldSave.Encode(change.State), change.State.ContentRevision);
        Check(saved.ExtensionState[unit.Id + "/heal/uses"] == 1 && saved.Units.Single(u => u.Id == unit.Id).Combatant.Profile.SkillSlots.Count == 4, "save restores skills and state");
        Reject(() => WorldSave.Decode(WorldSave.Encode(change.State), originalWorld.ContentRevision), "save incompatible content");
        var faulty = new RuleEventBus(new Dictionary<string, ExtensionSkill> { [healing.Id] = healing with { Effects = [new() {
            Event = "skill.activate", Operation = "heal", Script = "rewrite/scripts/test.lua", Function = "broken" }] } }, runtime);
        Reject(() => WorldSkillActions.Execute(world, world.Revision, unit.Id, "heal", null, faulty, started.Rules.Movement), "failed active transaction");
        Check(world.Factions.Single(f => f.Id == unit.Owner).Resources == funds && !world.ExtensionState.ContainsKey(unit.Id + "/heal/uses"), "failed script leaves original immutable");
        var camp = world.Factions.Single(f => f.Id == unit.Owner).Camp;
        Check(WorldVictory.Evaluate(world with { Round = 3 }, camp, started.Rules.Turns.Victory, started.Rules.Turns.NeutralCamps) == BattleOutcome.Victory, "custom conquest victory");
        Check(WorldVictory.Evaluate(world with { Round = 4 }, camp, started.Rules.Turns.Victory, started.Rules.Turns.NeutralCamps) == BattleOutcome.Defeat, "simultaneous defeat priority");
        var battle = content.Battle("conquest1"); var v = new ExtensionVictoryRules { Win = new() { Type = "round_reached", Round = 8 } };
        byte[] btl = battle.WithVictory(v); var parsed = LegacyBattle.Read(btl);
        Check(parsed.Victory!.Win.Round == 8 && parsed.ToLegacyBytes().SequenceEqual(battle.ToLegacyBytes()), "VICT body preserved");
        Check(parsed.WithVictory(null).SequenceEqual(battle.ToBytes()), "VICT strip");
        overrides["original/conquest1.btl"] = btl;
        Check(new ClientContent(Read, ["conquest1.btl"]).Start("conquest1", "fra").Rules.Turns.Victory.Custom!.Win.Round == 8, "BTL priority above mod victory");
        overrides.Remove("original/conquest1.btl");
        var p = unit.Combatant.Profile with { MinimumAttack = 20, MaximumAttack = 20, MinimumRange = 1, MaximumRange = 1, AttackBands = [new(0, 1)] };
        var attack = new Combatant { Profile = p, Health = p.MaxHealth };
        var target = attack with { Profile = p with { SkillSlots = [] }, Health = 1 };
        var lethal = Ew4Combat.Calculate(attack, target, 1, new(5), new() { Extensions = bus, LethalStrikePreventsCounterattack = true });
        Check(lethal.DefenderDamage >= 1 && !lethal.Counterattack && lethal.AttackerDamage == 0, "extension damage precedes lethal counter check");
        var originalManifest = overrides["rewrite/extension.json"];
        Put("rewrite/extension.json", new { schema = 1, apiVersion = 99 }); Reject(() => ExtensionLoader.Load(Read), "unknown API");
        overrides["rewrite/extension.json"] = originalManifest;
        var originalSkills = overrides["rewrite/definitions/skills.json"];
        Put("rewrite/definitions/skills.json", new[] { boost with { Effects = [new() { Event = "invented", Operation = "heal" }] } });
        Reject(() => ExtensionLoader.Load(Read), "unknown event"); overrides["rewrite/definitions/skills.json"] = originalSkills;
        var originalBindings = overrides["rewrite/definitions/unit-bindings.json"];
        Put("rewrite/definitions/unit-bindings.json", new[] { new ExtensionBinding(source.Combatant.Profile.Id, "append", [new("missing.skill", "missing")]) });
        Reject(() => ExtensionLoader.Load(Read), "unknown skill"); overrides["rewrite/definitions/unit-bindings.json"] = originalBindings;
        var nativeId = Ew4Combat.Skill(21);
        var overriddenCommander = commander with { Skills = [nativeId], SkillSlots = [], LegacySkillOverrides = [nativeId] };
        var attached = Ew4Commander.Attach(attack, overriddenCommander);
        Check(!attached.Skills.Contains(nativeId) && !attached.Has(nativeId) && RuleEventBus.Slots(attached).Any(s => s.Id == nativeId),
            "native override removed from raw experience skills but retained for extension dispatch");
        Check(Ew4Experience.CommanderGain(100, false, attached.Skills) == 100, "overridden native experience multiplier disabled");
        Reject(() => ExtensionLoader.ValidateVictory(new() { Win = null! }), "null victory root");
        Reject(() => ExtensionLoader.ValidateVictory(new() { Win = new() { Conditions = null! } }), "null condition array");
        Reject(() => ExtensionLoader.ValidateVictory(new() { Win = new() { Type = "all", Conditions = [null!] } }), "null nested condition");
        Reject(() => ExtensionLoader.ValidateVictory(new() { Win = new() { Type = "resources", Resources = new(-1, 0, 0) } }), "negative resource threshold");
        Reject(() => ExtensionLoader.ParseJson<ExtensionVictoryRules>(Encoding.UTF8.GetBytes("{\"win\":{},\"Win\":{}}")), "duplicate victory key");
        Reject(() => ExtensionLoader.ParseJson<ExtensionVictoryRules>(Encoding.UTF8.GetBytes("{\"imaginary\":true}")), "unknown victory member");
        var deep = new VictoryCondition();
        for (int i = 0; i < 14; i++) deep = new() { Type = "all", Conditions = [deep] };
        Reject(() => ExtensionLoader.ValidateVictory(new() { Win = deep }), "deep victory tree");
        var btlScript = new ExtensionVictoryRules { Win = new() { Type = "script", Script = "rewrite/scripts/test.lua", Function = "missing" } };
        overrides["original/conquest1.btl"] = battle.WithVictory(btlScript);
        Reject(() => new ClientContent(Read, ["conquest1.btl"]).Start("conquest1", "fra"), "BTL-only missing handler rejected before gameplay");
        overrides["rewrite/scripts/test.lua"] = Encoding.UTF8.GetBytes("function boost(ctx) return 1.5 end\nfunction heal(ctx) return {value=9,state={uses=(ctx.state.uses or 0)+1}} end\nfunction objective(ctx) local f=ctx:faction('" + world.ActiveFaction + "'); local c=ctx:cell(" + unit.Cell + "); local u=ctx:unit('" + unit.Id + "'); return ctx.playerCamp==f.camp and c.active and u.owner==f.id end");
        overrides["original/conquest1.btl"] = battle.WithVictory(btlScript with { Win = btlScript.Win with { Function = "objective" } });
        var instant = new ClientContent(Read, ["conquest1.btl"]).Start("conquest1", "fra");
        Check(instant.Session.World.Outcome == BattleOutcome.Victory && instant.Session.World.Phase == TurnPhase.Finished,
            "BTL Lua victory reads cell unit faction snapshots and evaluates at start");
        overrides.Remove("original/conquest1.btl");
        var disabledManifest = overrides["rewrite/extension.json"];
        overrides.Remove("rewrite/extension.json");
        Reject(() => builtin.Extensions.ValidateVictoryScripts(btlScript), "BTL script without enabled extension");
        overrides["rewrite/extension.json"] = disabledManifest;
        var validSkills = overrides["rewrite/definitions/skills.json"];
        overrides["rewrite/definitions/skills.json"] = Encoding.UTF8.GetBytes("[null]");
        Reject(() => ExtensionLoader.Load(Read), "null skill");
        overrides["rewrite/definitions/skills.json"] = Encoding.UTF8.GetBytes("[{\"id\":\"test.bad\",\"effects\":null}]");
        Reject(() => ExtensionLoader.Load(Read), "null effects");
        overrides["rewrite/definitions/skills.json"] = validSkills;
        var damageSkill = healing with { Target = "enemy", Range = 1000, Effects = [new() { Event = "skill.activate", Operation = "damage", Value = 100000 }] };
        var damageBus = new RuleEventBus(new Dictionary<string, ExtensionSkill> { [healing.Id] = damageSkill });
        var victim = world.Units.First(u => world.Factions.Single(f => f.Id == u.Owner).Camp != camp);
        var destroyed = WorldSkillActions.Execute(world, world.Revision, unit.Id, "heal", victim.Id, damageBus, started.Rules.Movement);
        Check(destroyed.State.Units.All(u => u.Id != victim.Id) && destroyed.Notices.Any(n => n.Kind == "unit.destroyed" && n.Subject == victim.Id)
            && destroyed.Notices.Any(n => n.Kind == "battle.damage" && n.Subject == victim.Id), "active damage shares backend death and damage notices");
        Reject(() => WorldSkillActions.Execute(world, world.Revision, unit.Id, "heal", unit.Id, damageBus, started.Rules.Movement), "enemy skill refuses own target");
        var report = Path.Combine(root, "rewrite/reports/extensions-20261020"); Directory.CreateDirectory(report);
        foreach (var pair in overrides.Where(p => p.Key.StartsWith("rewrite/", StringComparison.Ordinal)))
        {
            string file = Path.Combine(report, "example", pair.Key); Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllBytes(file, pair.Value);
        }
        File.WriteAllText(Path.Combine(report, "results.json"), JsonSerializer.Serialize(new { checks, errors = 0, profile = source.Combatant.Profile.Id, commander = commander.Id }));
        return checks;
    }
}
