using System.Text;
using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Persistence;

internal static class UnitTypeChecks
{
    internal static int Run(string root)
    {
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) throw new InvalidOperationException("Unit types: " + label); }
        void Reject(Action action, string label)
        {
            try { action(); } catch (RuleViolation) { checks++; return; }
            throw new InvalidOperationException("Unit types accepted " + label);
        }
        UnitTypeDefinition Type(string id) => new(id, id, id, id);
        TypeAggregation Rule(string mode) => new() { Mode = mode, Weights = mode == "weighted"
            ? new Dictionary<string, double> { ["infantry"] = 1, ["cavalry"] = 3 } : new Dictionary<string, double>() };
        UnitTypeRules Policy(string mode = "primary", string scope = "matched") => new() {
            PrimaryType = "infantry", Types = [Type("infantry"), Type("cavalry")],
            Stars = Rule(mode), Counters = Rule(mode), CounterScope = scope
        };
        UnitProfile Profile() => new() {
            Id = "fixture.types", Category = "infantry", Grade = "0", MaxHealth = 100, Movement = 6,
            MinimumAttack = 10, MaximumAttack = 10, AttackBands = [new(0, 1)],
            DamageMultipliers = new Dictionary<string, float> { ["infantry"] = 1, ["cavalry"] = 1, ["artillery"] = 1, ["naval"] = 1, ["fort"] = 1 }
        };
        var ordinary = new Combatant { Health = 100, Profile = Profile() };
        var hybrid = ordinary with { Profile = ordinary.Profile with { TypeRules = Policy() } };
        var commander = new Commander { Stars = new Dictionary<string, int> { ["infantry"] = 3, ["cavalry"] = 7 } };
        foreach (var (mode, expected) in new[] { ("primary", 3), ("max", 7), ("weighted", 6), ("sum", 10) })
        {
            var unit = hybrid with { Profile = hybrid.Profile with { TypeRules = Policy(mode) } };
            unit.Validate();
            Check(Ew4Commander.Attach(unit, commander).Stars == expected, mode + " stars");
            Check(Ew4Commander.Attach(unit, commander with { Stars = new Dictionary<string, int> { ["infantry"] = 12, ["cavalry"] = 12 } }).Stars
                == (mode == "sum" ? 24 : 12), mode + " preserves stars beyond five");
        }
        var fractional = Policy("weighted") with { Stars = new() { Mode = "weighted", Weights = new Dictionary<string, double> { ["infantry"] = 1, ["cavalry"] = 2 } } };
        Check(fractional.CommanderStars(commander) == 5, "weighted stars floor");
        Check((fractional with { StarRounding = "nearest" }).CommanderStars(commander) == 6, "weighted stars nearest");
        Check((fractional with { StarRounding = "ceiling" }).CommanderStars(commander) == 6, "weighted stars ceiling");
        var multiple = Policy() with { PrimaryTypes = ["infantry", "cavalry"], CategoryEffects = "primary" };
        foreach (var (mode, expected) in new[] { ("max", 7), ("weighted", 6), ("sum", 10) })
        {
            var multi = multiple with { PrimaryStars = Rule(mode), PrimaryCounters = Rule(mode) };
            multi.Validate();
            Check(multi.CommanderStars(commander) == expected, "multiple primary stars " + mode);
        }
        var threePrimaries = multiple with { PrimaryTypes = ["infantry", "cavalry", "artillery"], Types = [Type("infantry"), Type("cavalry"), Type("artillery")], PrimaryStars = new() { Mode = "sum" } };
        threePrimaries.Validate();
        Check(threePrimaries.CommanderStars(commander with { Stars = new Dictionary<string, int>(commander.Stars) { ["artillery"] = 5 } }) == 15, "three main types");
        var skilled = commander with { Skills = [Ew4Combat.Skill(13), Ew4Combat.Skill(12), Ew4Combat.Skill(11), Ew4Combat.Skill(10)], Items = [
            new("infantry.item", Ew4Commander.Effect(11), 2, "infantry"),
            new("cavalry.item", Ew4Commander.Effect(11), 4, "cavalry"),
            new("all.item", Ew4Commander.Effect(11), 8)] };
        var attached = Ew4Commander.Attach(hybrid, skilled);
        Check(Ew4Combat.AttackBounds(attached) == (12, 12), "both category skill bonuses stack");
        Check(attached.AttackBonus == 14, "both targeted items stack; global item applies once");
        var primaryOnly = Ew4Commander.Attach(hybrid with { Profile = hybrid.Profile with { TypeRules = Policy() with { CategoryEffects = "primary" } } }, skilled);
        Check(Ew4Combat.AttackBounds(primaryOnly) == (11, 11) && primaryOnly.AttackBonus == 10, "optional primary category effects");
        var multiAttached = Ew4Commander.Attach(hybrid with { Profile = hybrid.Profile with { TypeRules = multiple } }, skilled);
        Check(Ew4Combat.AttackBounds(multiAttached) == (12, 12) && multiAttached.AttackBonus == 14, "all main category effects retained");
        var itemSkill = new SkillSlot("demo.item", "item.1.passive");
        var equipment = commander with { Items = [new("a", "none", 0, "cavalry") { SkillSlots = [itemSkill] }] };
        Check(Ew4Commander.Attach(hybrid, equipment).SkillSlots.Contains(itemSkill), "secondary equipment extension included once");
        var condition = new ExtensionEffectCondition { SourceCategories = ["cavalry"], TargetCategories = ["infantry"] };
        Check(condition.Matches(hybrid, ordinary, 1), "secondary category in source condition");
        Check((condition with { TargetCategories = ["cavalry"] }).Matches(hybrid, hybrid, 1), "secondary category in target condition");
        Check(!(condition with { TargetCategories = ["artillery"] }).Matches(hybrid, hybrid, 1), "unowned category not matched");

        ExtensionEffect Counter(string type, double value, string ev = "combat.modify_damage", string operation = "damage_multiplier") => new() {
            Event = ev, Operation = operation, Value = value, When = ev == "combat.modify_damage"
                ? new() { TargetCategories = [type] } : new() { SourceCategories = [type] }
        };
        RuleEventBus Bus(params ExtensionEffect[] effects) => new(new Dictionary<string, ExtensionSkill> {
            ["demo.counters"] = new() { Id = "demo.counters", Effects = effects }
        });
        Combatant Bind(Combatant unit) => unit with { SkillSlots = [new("demo.counters", "unit.counter")] };
        int Damage(Combatant source, Combatant target, RuleEventBus? bus = null) =>
            Ew4Combat.Calculate(source, target, 1, new(123), new() { Extensions = bus }).DefenderDamage;
        Combatant Weapon(float infantry, float cavalry) => ordinary with { Profile = ordinary.Profile with {
            DamageMultipliers = new Dictionary<string, float>(ordinary.Profile.DamageMultipliers) { ["infantry"] = infantry, ["cavalry"] = cavalry }
        } };
        foreach (var (mode, expected) in new[] { ("primary", 15), ("max", 20), ("weighted", 18), ("sum", 35) })
        {
            var target = hybrid with { Profile = hybrid.Profile with { TypeRules = Policy(mode) } };
            Check(Damage(Weapon(1.5f, 2), target) == expected, mode + " weapon counters");
            Check(Damage(Bind(ordinary), target, Bus(Counter("infantry", 1.5), Counter("cavalry", 2))) == expected, mode + " skill counters");
            Check(Damage(Weapon(1.5f, 1), target) == 15, mode + " single infantry weakness is not diluted");
            Check(Damage(ordinary, target) == 10, mode + " no counter is neutral once");
            Check(Damage(Bind(Weapon(1.5f, 2)), target, Bus(Counter("infantry", 2), Counter("cavalry", 3)))
                == (mode == "primary" ? 30 : mode == "max" ? 60 : mode == "weighted" ? 52 : 90), mode + " weapon and skill use same type branch");
            var globals = Bus(Counter("infantry", 1.5), Counter("cavalry", 2), new() { Value = 2 }, new() { Operation = "damage_add", Value = 5 });
            Check(Damage(Bind(ordinary), target, globals) == expected * 2 + 5 || mode == "weighted"
                && Damage(Bind(ordinary), target, globals) == 42, mode + " global effects apply once after aggregation");
            var reverse = Ew4Combat.Calculate(target, Weapon(1.5f, 2), 1, new(123));
            Check(reverse.AttackerDamage == expected, mode + " retaliation uses defender policy");
            foreach (string scope in new[] { "matched", "all" })
            {
                var scoped = target with { Profile = target.Profile with { TypeRules = Policy(mode, scope) } };
                int wanted = scope == "matched" || mode is "primary" or "max" ? 15 : mode == "weighted" ? 11 : 25;
                Check(Damage(Weapon(1.5f, 1), scoped) == wanted, mode + " " + scope + " includes intended branches");
            }
        }
        var summed = hybrid with { Profile = hybrid.Profile with { TypeRules = Policy("sum") } };
        foreach (var (mode, expected) in new[] { ("max", 20), ("weighted", 18), ("sum", 35) })
        {
            var multiTarget = hybrid with { Profile = hybrid.Profile with { TypeRules = multiple with { PrimaryCounters = Rule(mode) } } };
            Check(Damage(Weapon(1.5f, 2), multiTarget) == expected, "multiple main counters " + mode);
            Check(Damage(Weapon(1.5f, 1), multiTarget) == 15, "single hit among multiple main types " + mode);
        }
        Check(Damage(Bind(ordinary), summed, Bus(Counter("infantry", 1.5), Counter("infantry", 2), Counter("cavalry", 2))) == 50,
            "same category stacks before category reduction");
        var maxed = hybrid with { Profile = hybrid.Profile with { TypeRules = Policy("max") } };
        Check(Damage(Bind(ordinary), maxed, Bus(Counter("cavalry", 2))) == 20, "secondary-only counter hits");
        Check(Damage(Bind(ordinary), maxed, Bus(Counter("artillery", 4))) == 10, "unmatched attack does not counter");
        var weightedTarget = hybrid with { Profile = hybrid.Profile with { TypeRules = Policy("weighted") } };
        Check(Damage(Bind(ordinary), weightedTarget, Bus(Counter("infantry", 1), Counter("cavalry", 2))) == 20,
            "neutral skill result does not dilute a single actual weakness");
        Check(Damage(ordinary, Bind(weightedTarget), Bus(Counter("infantry", 1, "combat.modify_incoming_damage"), Counter("cavalry", .5, "combat.modify_incoming_damage"))) == 5,
            "neutral incoming result does not dilute an actual defense");
        foreach (var (mode, expected) in new[] { ("primary", 5), ("max", 8), ("weighted", 7), ("sum", 13) })
        {
            var defended = Bind(hybrid with { Profile = hybrid.Profile with { TypeRules = Policy(mode) } });
            Check(Damage(ordinary, defended, Bus(Counter("infantry", .5, "combat.modify_incoming_damage"), Counter("cavalry", .8, "combat.modify_incoming_damage"))) == expected,
                mode + " type-specific incoming defenses");
        }
        var lua = new ExtensionScriptRuntime(new Dictionary<string, string> { ["rewrite/types.lua"] =
            "function counter(ctx) if ctx.target.primaryType ~= 'infantry' or #ctx.target.types ~= 2 then error('missing types') end if ctx.targetType == 'cavalry' then return 2 else return 1.5 end end" });
        var scripted = new RuleEventBus(new Dictionary<string, ExtensionSkill> { ["demo.counters"] = new() { Id = "demo.counters", Effects = [
            new() { Script = "rewrite/types.lua", Function = "counter", When = new() { TargetCategories = ["infantry", "cavalry"] } }
        ] } }, lua);
        Check(Damage(Bind(ordinary), summed, scripted) == 35, "Lua gets current type and complete type list");
        var nonFinite = Bus(Counter("infantry", double.NaN));
        Reject(() => Damage(Bind(ordinary), maxed, nonFinite), "non-finite counter result");

        foreach (var invalid in new[] { Policy() with { Types = [] }, Policy() with { PrimaryType = "missing" },
            Policy() with { PrimaryTypes = [] }, Policy() with { PrimaryTypes = ["infantry", "infantry"] },
            Policy() with { PrimaryTypes = ["infantry", "missing"] }, Policy() with { PrimaryTypes = ["cavalry", "infantry"] },
            Policy() with { Types = [Type("infantry"), Type("infantry")] }, Policy() with { CounterScope = "unknown" },
            Policy() with { Stars = new() { Mode = "unknown" } },
            Policy() with { Stars = new() { Mode = "weighted", Weights = new Dictionary<string, double> { ["infantry"] = 1 } } },
            Policy() with { Stars = Rule("weighted") with { Weights = new Dictionary<string, double> { ["infantry"] = 0, ["cavalry"] = 1 } } },
            Policy() with { Stars = Rule("weighted") with { Weights = new Dictionary<string, double> { ["infantry"] = double.NaN, ["cavalry"] = 1 } } },
            Policy() with { Stars = new() { Weights = new Dictionary<string, double> { ["infantry"] = 1 } } }
        }) Reject(invalid.Validate, "invalid policy");
        Reject(() => Policy("sum").CommanderStars(commander with { Stars = new Dictionary<string, int> { ["infantry"] = int.MaxValue, ["cavalry"] = 1 } }), "star overflow");

        var world = WorldChecks.Example();
        var plainSave = WorldSave.Encode(world);
        Check(!Encoding.UTF8.GetString(plainSave).Contains("typeRules"), "original saves omit new field");
        var weights = new Dictionary<string, double> { ["infantry"] = 1, ["cavalry"] = 3 };
        var typeArray = Policy("weighted").Types.ToArray();
        var mutable = Policy("weighted") with { Types = typeArray, Stars = Rule("weighted") with { Weights = weights } };
        world = world with { Units = world.Units.Select((u, i) => i == 1 ? u with { Combatant = hybrid with { Profile = hybrid.Profile with { TypeRules = mutable } } } : u).ToArray() };
        var frozen = world.Copy();
        weights["cavalry"] = 100; typeArray[1] = Type("artillery");
        Check(frozen.Units[1].Combatant.Profile.TypeRules!.CommanderStars(commander) == 6, "snapshots own reducer weights and type arrays");
        var encoded = WorldSave.Encode(frozen);
        var restored = WorldSave.Decode(encoded, frozen.ContentRevision);
        Check(WorldSave.Encode(restored).SequenceEqual(encoded), "type policy save round trip exact bytes");
        var multiWorld = frozen with { Units = frozen.Units.Select(u => u with { Combatant = u.Combatant with {
            Profile = u.Combatant.Profile with { TypeRules = threePrimaries } } }).ToArray() };
        var multiBytes = WorldSave.Encode(multiWorld);
        Check(WorldSave.Decode(multiBytes, multiWorld.ContentRevision).Units[0].Combatant.Profile.TypeRules!.PrimaryTypes!.Count == 3, "multiple main types survive world save");
        Check(restored.Units[1].Combatant.Profile.TypeRules!.Counters.Mode == "weighted", "counter policy survives save");
        Check(ScenarioRules.Match(restored, new() { Type = "unit_count", Faction = "winner", Category = "cavalry", Compare = "eq", Value = 1 }), "events count secondary types once");
        var receiving = restored.Units[1];
        Check(CommandOrders.Matches(restored, receiving, receiving, new() { Categories = ["cavalry"] }), "order selector recognizes secondary type");
        Check(!CommandOrders.Matches(restored, receiving, receiving, new() { Categories = ["artillery"] }), "order selector rejects absent type");
        Check(CommandOrders.Matches(restored, receiving, receiving, new() { Abilities = ["cavalry"] }), "order selector recognizes secondary ability");
        var layers = restored with { UnitLayers = new() { Enabled = true, Profiles = new Dictionary<string, UnitLayerProfile> {
            [restored.Units[0].Combatant.Profile.Id] = new() { TargetCategories = ["cavalry"] }
        } } };
        layers.UnitLayers!.Validate();
        Check(WorldUnitLayers.CanAttack(layers, layers.Units[0], layers.Units[1]), "layer targeting recognizes secondary category");
        Check(!WorldUnitLayers.CanAttack(layers, layers.Units[0], layers.Units[1] with { Combatant = ordinary }), "layer targeting rejects ordinary non-cavalry");
        var aiHybrid = new AiUnitFacts { Category = "infantry", Types = ["infantry", "cavalry"], Health = 100, MaximumHealth = 100 };
        var aiOrdinary = aiHybrid with { Types = [] };
        var aiRules = new AiTacticalRules();
        long AiScore(AiTacticalRules rules) => AiTactics.AttackScore(aiOrdinary, aiHybrid, new(), new(), false, rules);
        Check(AiScore(aiRules with { Modifiers = [new() { DefenderCategories = ["cavalry"], Bonus = 42 }] }) == AiScore(aiRules) + 42,
            "AI target modifiers see secondary category");
        Check(AiScore(aiRules with { Modifiers = [new() { DefenderCategories = ["infantry"], ExcludedDefenderCategories = ["cavalry"], Bonus = 42 }] }) == AiScore(aiRules),
            "AI exclusion matches any owned type");

        var abilities = new CommanderAbilityConfiguration { Schema = 1, Abilities = [new("demo.motor", "摩托化指挥", "upgrade_tag_cavalry.png", 4)] };
        var config = new UnitTypeConfiguration { Schema = 1, Types = new() { ["demo.motor"] = new("摩托化", "demo.motor", "cavalry") }, Profiles = new() {
            ["ew4.unit.fra.light_infantry.0"] = new() { SecondaryTypes = ["cavalry", "demo.motor"], Stars = new() { Mode = "sum" }, Counters = new() { Mode = "max" } }
        } };
        config.Validate(abilities);
        byte[] Read(string path) => path switch {
            "rewrite/extension.json" => JsonSerializer.SerializeToUtf8Bytes(new { schema = 1, apiVersion = 3, unitTypes = "rewrite/types.json", commanderAbilities = "rewrite/abilities.json" }),
            "rewrite/types.json" => JsonSerializer.SerializeToUtf8Bytes(config, ExtensionLoader.Json),
            "rewrite/abilities.json" => JsonSerializer.SerializeToUtf8Bytes(abilities, ExtensionLoader.Json),
            _ => File.ReadAllBytes(Path.Combine(root, "rewrite/data", path.StartsWith("data/") ? "legacy/" + path[5..] : path))
        };
        var extension = ExtensionLoader.Load(Read);
        var catalog = LegacyCatalogFiles.Load(Read);
        var runtime = LegacyRuntimeCatalog.FromJson(extension.PatchCatalog(catalog.Catalog.ToJsonString()));
        extension.ConfigureRuntime(runtime);
        var imported = runtime.Profiles["ew4.unit.fra.light_infantry.0"].Profile;
        Check(imported.TypeRules!.PrimaryType == "infantry" && imported.Category == "infantry", "omitted primary keeps original category");
        Check(UnitTypes.Ids(imported).SequenceEqual(new[] { "infantry", "cavalry", "demo.motor" }), "loader expands primary and all secondary types");
        Check(Ew4Commander.Attach(new() { Profile = imported, Health = imported.MaxHealth }, runtime.Commanders[1].Definition).Stars
            == runtime.Commanders[1].Definition.Stars["infantry"] + runtime.Commanders[1].Definition.Stars["cavalry"] + 4, "custom ability and legacy stars combine after import");
        var originalRevision = extension.Revision;
        config = config with { Profiles = new() { ["ew4.unit.fra.light_infantry.0"] = new() { PrimaryTypes = ["infantry", "cavalry"], SecondaryTypes = ["demo.motor"], PrimaryStars = new() { Mode = "sum" } } } };
        var multiRuntime = LegacyRuntimeCatalog.FromJson(ExtensionLoader.Load(Read).PatchCatalog(catalog.Catalog.ToJsonString()));
        var multiProfile = multiRuntime.Profiles["ew4.unit.fra.light_infantry.0"].Profile;
        Check(multiProfile.TypeRules!.PrimaryTypes!.Count == 2 && multiProfile.Category == "infantry", "loader separates multiple main types from physical template");
        config = config with { Profiles = new() { ["ew4.unit.fra.light_infantry.0"] = config.Profiles.Values.Single() with { PhysicalCategory = "cavalry" } } };
        var physicalRuntime = LegacyRuntimeCatalog.FromJson(ExtensionLoader.Load(Read).PatchCatalog(catalog.Catalog.ToJsonString()));
        Check(physicalRuntime.Profiles["ew4.unit.fra.light_infantry.0"].Profile.Category == "cavalry", "physical template override is explicit");
        config = config with { Profiles = new() { ["ew4.unit.fra.light_infantry.0"] = config.Profiles.Values.Single() with { Counters = new() { Mode = "sum" } } } };
        Check(ExtensionLoader.Load(Read).Revision != originalRevision, "reducer policy affects content fingerprint");
        var vanilla = new ClientContent(path => File.ReadAllBytes(Path.Combine(root, "rewrite/data", path.StartsWith("data/") ? "legacy/" + path[5..] : path)),
            Directory.EnumerateFiles(Path.Combine(root, "rewrite/data/original"), "*.btl"));
        string deployedProfile = vanilla.Start("conquest1", "fra").Session.World.Units.First(u => u.Combatant.Profile.Category == "infantry").Combatant.Profile.Id;
        config.Profiles[deployedProfile] = new() { SecondaryTypes = ["cavalry"], Stars = new() { Mode = "max" }, Counters = new() { Mode = "max" } };
        var content = new ClientContent(Read, Directory.EnumerateFiles(Path.Combine(root, "rewrite/data/original"), "*.btl"));
        var started = content.Start("conquest1", "fra");
        Check(started.Session.World.Units.Any(u => u.Combatant.Profile.TypeRules != null), "real scenario loads extended unit templates");
        var startSave = WorldSave.Encode(started.Session.World);
        Check(WorldSave.Encode(WorldSave.Decode(startSave, started.Session.World.ContentRevision)).SequenceEqual(startSave), "real scenario save preserves mixed unit templates");
        var missing = config with { Profiles = new() { ["unknown.profile"] = new() { SecondaryTypes = ["cavalry"] } } };
        config = missing;
        Reject(() => ExtensionLoader.Load(Read).PatchCatalog(catalog.Catalog.ToJsonString()), "unknown profile");
        config = new() { Schema = 1, Types = new() { ["demo.bad"] = new("坏能力", "demo.missing") } };
        Reject(() => config.Validate(abilities), "unknown ability");
        config = new() { Schema = 1, Profiles = new() { ["ew4.unit.fra.light_infantry.0"] = new() { SecondaryTypes = ["cavalry", "cavalry"] } } };
        Reject(() => config.Validate(abilities), "duplicate secondary");
        config = new() { Schema = 1, Profiles = new() { ["ew4.unit.fra.light_infantry.0"] = new() { SecondaryTypes = ["infantry"] } } };
        Reject(() => ExtensionLoader.Load(Read).PatchCatalog(catalog.Catalog.ToJsonString()), "primary repeated as secondary");
        config = new() { Schema = 1, Profiles = new() { ["ew4.unit.fra.light_infantry.0"] = new() { PrimaryTypes = ["infantry", "cavalry"], PrimaryType = "infantry" } } };
        Reject(() => config.Validate(abilities), "conflicting primary syntax");
        config = new() { Schema = 1, Profiles = new() { ["ew4.unit.fra.light_infantry.0"] = new() { PrimaryTypes = [] } } };
        Reject(() => config.Validate(abilities), "empty primary list");
        config = new() { Schema = 1, Profiles = new() { ["ew4.unit.fra.light_infantry.0"] = new() { SecondaryTypes = [null!] } } };
        Reject(() => config.Validate(abilities), "null secondary ID");
        config = new() { Schema = 1, Types = new() { ["demo.new"] = new("独立新类", "demo.motor") }, Profiles = new() {
            ["ew4.unit.fra.light_infantry.0"] = new() { SecondaryTypes = ["demo.new"] } } };
        Reject(() => ExtensionLoader.Load(Read).PatchCatalog(catalog.Catalog.ToJsonString()), "missing new category counter table");
        config = config with { Types = new() { ["demo.new"] = new("独立新类", "demo.motor", "cavalry") } };
        var explicitCatalog = catalog.Catalog.DeepClone().AsObject();
        var explicitAttacker = explicitCatalog["profiles"]!.AsArray().First()!;
        explicitAttacker["damage_multipliers"]!["demo.new"] = 3;
        var explicitRuntime = LegacyRuntimeCatalog.FromJson(ExtensionLoader.Load(Read).PatchCatalog(explicitCatalog.ToJsonString()));
        Check(explicitRuntime.Profiles[(string)explicitAttacker["id"]!].Profile.DamageMultipliers["demo.new"] == 3,
            "explicit custom type multiplier survives loader");
        var explicitTarget = hybrid with { Profile = hybrid.Profile with { TypeRules = Policy("max") with {
            Types = [Type("infantry"), new("demo.new", "新类", "demo.motor", "cavalry")] } } };
        Check(Damage(ordinary with { Profile = ordinary.Profile with { DamageMultipliers = new Dictionary<string, float>(ordinary.Profile.DamageMultipliers) { ["demo.new"] = 3 } } }, explicitTarget) == 30,
            "explicit custom multiplier takes priority over fallback");
        Check(Damage(Weapon(1, 2), explicitTarget) == 20, "custom type fallback counter applies");
        Reject(() => ExtensionLoader.Load(p => p == "rewrite/extension.json" ? JsonSerializer.SerializeToUtf8Bytes(new {
            schema = 1, apiVersion = 2, unitTypes = "rewrite/types.json" }) : Read(p)), "API2 host rejects multiple types");
        return checks;
    }
}
