using System.Text;
using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Persistence;

internal static class NativeSkillCompositionChecks
{
    public static int Run(string root)
    {
        int checks = 0;
        void Check(bool ok, string label) { checks++; if (!ok) throw new Exception("Native composition: " + label); }
        void Reject(Action action, string label) {
            try { action(); } catch (Exception e) when (e is RuleViolation or JsonException) { checks++; return; }
            throw new Exception("Native composition accepted " + label);
        }
        SkillSlot Slot(params NativeSkillEffect[] effects) => new("test.composed", "test.instance") { NativeEffects = effects };
        NativeSkillEffect Effect(int id, string? key = null, double value = 0) => new() { Type = Ew4Combat.Skill(id),
            Parameters = key == null ? new Dictionary<string, double>() : new Dictionary<string, double> { [key] = value } };
        Combatant Actor(string category = "infantry") => new() { Health = 100, Profile = new() { Id = "test." + category,
            Category = category, MaxHealth = 100, Movement = 6, MinimumAttack = 10, MaximumAttack = 12,
            AttackBands = [new(60, 3), new(0, 1)], DamageMultipliers = new Dictionary<string, float> {
                ["infantry"] = 1, ["cavalry"] = 1, ["artillery"] = 1, ["naval"] = 1, ["fort"] = 1 } } };
        foreach (int id in Enumerable.Range(0, 40))
        {
            var native = new Commander { Skills = [Ew4Combat.Skill(id)] };
            var composed = new Commander { Skills = ["test.composed"], SkillSlots = [Slot(Effect(id))] };
            foreach (string category in new[] { "infantry", "artillery", "cavalry", "naval", "fort" })
            {
                Check(Ew4Commander.Resolve(native, category) == Ew4Commander.Resolve(composed, category), "default commander semantics " + id + "/" + category);
                var a = Ew4Commander.Attach(Actor(category), native);
                var b = Ew4Commander.Attach(Actor(category), composed);
                foreach (string target in new[] { "infantry", "naval", "fort" })
                    Check(Ew4Combat.Calculate(a, Actor(target), 1, new(123)) == Ew4Combat.Calculate(b, Actor(target), 1, new(123)),
                        "default combat and RNG " + id + "/" + category + "/" + target);
                Check(Ew4Combat.Calculate(Actor(), a, 1, new(145)) == Ew4Combat.Calculate(Actor(), b, 1, new(145)), "incoming semantics " + id + "/" + category);
            }
        }
        foreach (var template in LegacySkillParameters.Default.Skills)
        {
            int id = int.Parse(template.Key[10..]);
            var parameters = template.Value.ToDictionary(p => p.Key, p => p.Key switch {
                "multiplier" => 1.25, "bonus" => 4d, "percent" => 37d, "gain" => 2d, _ => 8d });
            var global = LegacySkillParameters.FromOverrides(new Dictionary<string, Dictionary<string, double>> { [template.Key] = parameters });
            var native = new Commander { Skills = [template.Key] };
            var composed = new Commander { SkillSlots = [Slot(new NativeSkillEffect { Type = template.Key, Parameters = parameters })] };
            foreach (string category in new[] { "infantry", "cavalry", "artillery", "naval", "fort" })
            {
                Check(Ew4Commander.Resolve(native, category, global) == Ew4Commander.Resolve(composed, category), "tuned commander equivalence " + id + "/" + category);
                var a = Ew4Commander.Attach(Actor(category), native, global);
                var b = Ew4Commander.Attach(Actor(category), composed);
                Check(Ew4Combat.Calculate(a, Actor("fort"), 1, new(17), new() { LegacySkills = global })
                    == Ew4Combat.Calculate(b, Actor("fort"), 1, new(17)), "tuned outgoing and RNG " + id + "/" + category);
                Check(Ew4Combat.Calculate(Actor(), a, 1, new(37), new() { LegacySkills = global })
                    == Ew4Combat.Calculate(Actor(), b, 1, new(37)), "tuned incoming and RNG " + id + "/" + category);
                Check(Ew4Experience.CommanderGain(100, id == 19, a.Skills, skillParameters: global, source: a)
                    == Ew4Experience.CommanderGain(100, id == 19, b.Skills, source: b), "tuned experience equivalence " + id);
            }
        }
        var strong = Actor("artillery") with { SkillSlots = [Slot(Effect(4, "multiplier", 2.25), Effect(7, "bonus", 5), Effect(8, "bonus", 5), Effect(31, "percent", 100))] };
        var battle = Ew4Combat.Calculate(strong, Actor("fort"), 2, new(7));
        Check(battle.DefenderDamage == 114 && battle.OffensiveProc, "composed bounds, proc and fort multiplier: " + battle.DefenderDamage);
        var weak = strong with { SkillSlots = [Slot(Effect(4, "multiplier", 1.1))] };
        Check(NativeSkillComposition.Value(weak, 4, "multiplier", 1.5) == 1.1, "can lower a composite below the native default");
        Check(NativeSkillComposition.Value(strong, 4, "multiplier", 1.5) == 2.25 && LegacySkillParameters.Default.Multiplier(4) == 1.5f, "independent skills do not leak parameters");
        var duplicate = weak with { SkillSlots = [weak.SkillSlots[0], Slot(Effect(4, "multiplier", 2)) with { InstanceId = "second" }] };
        Check(NativeSkillComposition.Value(duplicate, 4, "multiplier", 1.5) == 2, "same type selects strongest");
        Check(NativeSkillComposition.Value(weak with { Skills = [Ew4Combat.Skill(4)] }, 4, "multiplier", 1.5) == 1.5, "real native skill participates once");
        var shield = Actor("naval") with { SkillSlots = [Slot(Effect(16, "multiplier", .5), Effect(32, "percent", 100))] };
        Check(Ew4Combat.Calculate(Actor(), shield, 2, new(7)).DefenderDamage == 1, "incoming parameters belong to the defender");
        Check(Ew4Combat.Calculate(shield, Actor(), 1, new(7)).DefensiveProc == false, "defense proc is not offensive");
        var xp = Actor() with { SkillSlots = [Slot(Effect(19, "multiplier", 3), Effect(20, "multiplier", 2))] };
        Check(Ew4Experience.CommanderGain(100, true, [], source: xp) == 300 && Ew4Experience.CommanderGain(100, false, [], source: xp) == 200, "title and rank XP");
        Check(Ew4Experience.CommanderGain(100, false, [], 50, source: xp) == 50, "equipment XP retains priority");
        var profile = Actor() with { Profile = Actor().Profile with { SkillSlots = [Slot(Effect(3), Effect(14))] } };
        Check(profile.Has(Ew4Combat.Skill(3)) && UnitTypes.IgnoresEvasion(profile), "profile binding has native booleans");
        var world = WorldChecks.Example();
        var withEffects = world with { Units = world.Units.Select(u => u with { Combatant = strong }).ToArray() };
        byte[] saved = WorldSave.Encode(withEffects);
        var restored = WorldSave.Decode(saved, world.ContentRevision);
        Check(WorldSave.Encode(restored).SequenceEqual(saved) && restored.Units[0].Combatant.Has(Ew4Combat.Skill(4)), "exact save round trip");
        Check(!Encoding.UTF8.GetString(WorldSave.Encode(world)).Contains("nativeEffects"), "old saves omit the new property");
        var mutable = new Dictionary<string, double> { ["multiplier"] = 2 };
        var frozen = (world with { Units = world.Units.Select(u => u with { Combatant = u.Combatant with {
            SkillSlots = [Slot(new NativeSkillEffect { Type = Ew4Combat.Skill(4), Parameters = mutable })] } }).ToArray() }).Copy();
        mutable["multiplier"] = 99;
        Check(NativeSkillComposition.Value(frozen.Units[0].Combatant, 4, "multiplier", 1.5) == 2, "world copies own parameter snapshots");
        foreach (var bad in new[] { Effect(40), Effect(4, "bonus", 2), Effect(4, "multiplier", -1), Effect(4, "multiplier", double.NaN),
            Effect(31, "percent", 101), Effect(7, "bonus", .5), Effect(3, "bonus", 1) })
            Reject(() => NativeSkillComposition.Validate([bad]), bad.Type);
        Reject(() => NativeSkillComposition.Validate([Effect(4), Effect(4)]), "duplicate types");
        var oldSlot = new SkillSlot("test.old", "old");
        Check(ReferenceEquals(oldSlot, NativeSkillComposition.Bind(oldSlot, new Dictionary<string, ExtensionSkill> {
            [oldSlot.Id] = new() { Id = oldSlot.Id, NativeSkills = [Ew4Combat.Skill(4)] } })), "old nativeSkills does not gain new serialized fields");

        string example = Path.Combine(root, "rewrite/mod-kit/examples/native-skill-composition");
        var files = Directory.EnumerateFiles(Path.Combine(example, "rewrite"), "*", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(example, p).Replace('\\', '/'), File.ReadAllBytes);
        byte[] Read(string p) => files.TryGetValue(p, out var data) ? data : throw new FileNotFoundException(p);
        var extension = ExtensionLoader.Load(Read);
        byte[] Baseline(string p) => File.ReadAllBytes(Path.Combine(root, "rewrite/data", p.StartsWith("data/", StringComparison.Ordinal) ? "legacy/" + p[5..] : p));
        string catalog = LegacyCatalogFiles.Load(Baseline).Catalog.ToJsonString();
        var runtime = LegacyRuntimeCatalog.FromJson(extension.PatchCatalog(catalog));
        var definition = runtime.Commanders.Values.Single(c => c.Definition.Id == "ew4.commander.1").Definition;
        Check(definition.HasSkill(4) && definition.HasSkill(33), "author example patches runtime commander slots");
        Check(Ew4Commander.Resolve(definition, "artillery").MovementBonus == definition.Movement + 4, "author movement override");
        Check(NativeSkillComposition.Value(definition, 33, "gain", 1) == 2, "author inheritance parameter");
        byte[] manifest = files["rewrite/extension.json"];
        files["rewrite/extension.json"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(manifest).Replace("\"apiVersion\": 3", "\"apiVersion\": 2"));
        Reject(() => ExtensionLoader.Load(Read), "API 2 composition"); files["rewrite/extension.json"] = manifest;
        byte[] skillsFile = files["rewrite/definitions/skills.json"];
        files["rewrite/definitions/skills.json"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(skillsFile).Replace("\"kind\": \"passive\"", "\"kind\": \"active\""));
        Reject(() => ExtensionLoader.Load(Read), "active native composition"); files["rewrite/definitions/skills.json"] = skillsFile;
        Check(extension.Revision == ExtensionLoader.Load(Read).Revision, "deterministic revision");
        files["rewrite/definitions/skills.json"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(skillsFile).Replace("2.25", "2.5"));
        Check(extension.Revision != ExtensionLoader.Load(Read).Revision, "parameters enter content identity");
        files["rewrite/definitions/skills.json"] = skillsFile;
        byte[] Configured(string p) => files.TryGetValue(p, out var data) ? data : Baseline(p);
        var content = new ClientContent(Configured, ["conquest1.btl"]);
        var start = content.Start("conquest1", "fra");
        var rules = start.Rules.Commanders with { Definitions = new Dictionary<string, Commander> { [definition.Id] = definition }, AllowReplacement = true };
        var assignmentWorld = world with { Commanders = [new() { Id = definition.Id, Owner = "winner" }], Units = world.Units.Select(u =>
            u.Id == "unit.2" ? u with { Combatant = Actor("artillery"), RemainingMovement = 6 } : u).ToArray() };
        var assigned = WorldCommanders.Assign(assignmentWorld, 0, "unit.2", definition.Id, rules).State;
        var assignedUnit = assigned.Units.Single(u => u.Id == "unit.2");
        Check(assignedUnit.Combatant.Has(Ew4Combat.Skill(4)) && assignedUnit.Combatant.Profile.Movement == 10 + definition.Movement, "actual assignment attaches composite and movement");
        var detached = WorldCommanders.Detach(assigned, assigned.Revision, assignedUnit.Id, rules).State;
        Check(!detached.Units.Single(u => u.Id == "unit.2").Combatant.Has(Ew4Combat.Skill(4)), "detach removes the composition");
        var reassigned = WorldCommanders.Assign(detached, detached.Revision, assignedUnit.Id, definition.Id, rules).State;
        Check(reassigned.Units.Single(u => u.Id == "unit.2").Combatant.Profile.Movement == assignedUnit.Combatant.Profile.Movement, "reassign cannot accumulate movement");
        foreach (int id in new[] { 25, 26, 27, 28 })
        {
            var discounted = assignedUnit with { Combatant = assignedUnit.Combatant with { SkillSlots = [Slot(Effect(id, "percent", 23))] } };
            var quote = WorldSupportActions.Price(discounted, new() { Cost = new(101, 30, 40), DiscountSkill = Ew4Combat.Skill(id) });
            Check(quote == new Resources(23, 30, 40), "real purchase preserves resource kinds and truncation " + id);
        }
        var upgradeUnit = assignedUnit with { Combatant = assignedUnit.Combatant with { SkillSlots = [Slot(Effect(30, "percent", 23))] } };
        var upgradeWorld = assigned with { Units = [upgradeUnit], Cells = assigned.Cells.Select((c, i) => i == upgradeUnit.Cell ? c with { BuildingKind = "city", BuildingLevel = 1 } : c).ToArray() };
        Check(WorldImprovements.BuildingUpgradeCost(upgradeWorld, upgradeUnit.Cell, new() { Steps = [new("city", 1, 2, new(101, 51, 0))] }) == new Resources(23, 11, 0), "real building quote uses local native parameters");
        var accountRules = content.Catalogs.Accounts.Rules() with { Definitions = new Dictionary<string, Commander> {
            [definition.Id] = definition, ["receiver"] = new() { Id = "receiver" } } };
        var learning = new CommanderLearningState(new(0, 0), new(0, 0), LegacyCommanderAccounts.Abilities.ToDictionary(a => a, _ => 1));
        var account = new PlayerAccount { Id = "test.player", ContentRevision = "test.composition", Medals = 100000,
            Roster = [new("donor", definition.Id, learning, 0, []), new("learner", "receiver", learning, 0, [])] };
        var inherited = AccountCommanders.Inherit(account, account.Revision, "donor", "learner", [], accountRules);
        Check(inherited.Roster.Single().Learning.Abilities["infantry"] == 3, "actual account inheritance uses composed gain");
        var equipment = new Equipment("test.item", "", 0, "artillery") { SkillSlots = [Slot(Effect(6, "bonus", 7), Effect(4, "multiplier", 3))] };
        var equipped = new Commander { Items = [equipment] };
        Check(Ew4Commander.Resolve(equipped, "artillery").MovementBonus == 7 && Ew4Commander.Resolve(equipped, "infantry").MovementBonus == 0, "equipment native effects honor category restrictions");
        Check(NativeSkillComposition.Value(Ew4Commander.Attach(Actor("artillery"), equipped), 4, "multiplier", 1.5) == 3, "equipment composite reaches combatant");
        return checks;
    }
}
