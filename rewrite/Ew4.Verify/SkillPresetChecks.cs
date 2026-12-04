using System.Text;
using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Persistence;

internal static class SkillPresetChecks
{
    internal static int Run(string root)
    {
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) throw new InvalidOperationException("Skill presets: " + label); }
        void Reject(Action action, string label)
        {
            try { action(); } catch (Exception e) when (e is RuleViolation or JsonException) { checks++; return; }
            throw new InvalidOperationException("Skill presets accepted " + label);
        }
        string example = Path.Combine(root, "rewrite/mod-kit/examples/skill-presets");
        var files = Directory.EnumerateFiles(example, "*.json", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(example, p).Replace('\\', '/'), File.ReadAllBytes, StringComparer.Ordinal);
        byte[] Read(string path) => files.TryGetValue(path, out var bytes) ? bytes : File.ReadAllBytes(Path.Combine(root,
            path.StartsWith("data/", StringComparison.Ordinal) ? "rewrite/data/legacy/" + path[5..] : "rewrite/data/" + path));
        var extension = ExtensionLoader.Load(Read);
        var all = extension.Bus;
        Check(all.Skills.Count == 20 && all.PresetsEnabled, "all readable author presets load");
        Check(all.Skills["preset.item_reference"].Preset!.EquipmentEffects!.FullAttackRolls, "item reference resolves current Mod equipment");
        Check(all.Skills.Values.All(s => s.NameKey.Length > 0 && s.DescriptionKey.Length > 0), "generated descriptions include every preset");
        RuleEventBus Bus(string name, SkillPreset? patch = null)
        {
            var skill = all.Skills["preset." + name];
            if (patch != null) skill = skill with { Preset = patch };
            SkillPresets.Validate(skill, 3);
            return new(new Dictionary<string, ExtensionSkill> { [skill.Id] = skill });
        }
        var fixture = WorldChecks.Example();
        Combatant Actor(string name, string category = "infantry") => fixture.Units[1].Combatant with {
            SkillSlots = [new("preset." + name, "unit." + name)],
            Profile = fixture.Units[1].Combatant.Profile with { Category = category, Grade = "0",
                DamageMultipliers = new Dictionary<string, float> { ["infantry"] = 1, ["cavalry"] = 1, ["artillery"] = 1 } } };
        var plain = Actor("unbound");
        foreach (var name in new[] { "march", "guard", "supply", "attack", "attack_flag", "defense_flag", "healing_flag", "drum" })
            Check(Bus(name).Skills.Count == 1, "equipment preset " + name);
        Check(Bus("march").MovementBudget(Actor("march")) == plain.Profile.Movement + 1, "equipment movement is a budget, not a repeated refill");
        var armored = SkillPresets.OwnCombat(Actor("guard") with { Armor = 3 }, Bus("guard"));
        Check(armored.DefenseBonus == 1 && armored.Armor == 3, "equipment flat defense retains armor");
        Check(SkillPresets.OwnCombat(Actor("attack"), Bus("attack")).AttackBonus == 2, "equipment flat attack");
        var wounded = Actor("drum", "cavalry") with { Health = 20,
            Profile = Actor("drum", "cavalry").Profile with { AttackBands = [new(50, 5), new(0, 1)] } };
        Check(Ew4Combat.AttackCount(wounded) == 1 && Ew4Combat.AttackCount(wounded, Bus("drum")) == 5, "drum preserves full rolls for non-infantry");
        Check(SkillPresets.FieldHealing(Actor("supply"), Bus("supply")) == 3, "field resupply effect");
        var buffed = fixture.Units[1] with { Cell = 4, Combatant = Actor("attack_flag") };
        var friend = fixture.Units[1] with { Id = "friend", Cell = 5, Combatant = plain };
        var world = fixture with { Units = [fixture.Units[0], buffed, friend] };
        Check(SkillPresets.Context(world, friend, plain, Bus("attack_flag")).AttackBonus == 1, "flag follows current adjacent friendly positions");
        Check(SkillPresets.Context(world, buffed, buffed.Combatant, Bus("attack_flag")).AttackBonus == 0, "flag excludes source");
        var moved = world with { Units = world.Units.Select(u => u.Id == friend.Id ? u with { Cell = 0 }
            : u.Id == fixture.Units[0].Id ? u with { Cell = 8 } : u).ToArray() };
        Check(SkillPresets.Context(moved, moved.Units.Last(), plain, Bus("attack_flag")).AttackBonus == 0, "moving out removes flag bonus");
        world = world with { Units = [fixture.Units[0], buffed with { Combatant = Actor("healing_flag") }, friend] };
        Check(SkillPresets.AdjacentHealing(world, friend, Bus("healing_flag")) == 2, "adjacent healing uses skill source without an equipment slot");
        world = world with { Units = [fixture.Units[0], buffed with { Combatant = Actor("defense_flag") }, friend] };
        Check(SkillPresets.Context(world, friend, plain, Bus("defense_flag")).DefenseBonus == 1, "defense aura");
        var resting = fixture.Units[1] with { Combatant = Actor("supply") with { Health = 50 }, Cell = 4 };
        var recoveryWorld = fixture with { Units = [fixture.Units[0], resting] };
        var recovered = WorldTurns.EndTurn(recoveryWorld, recoveryWorld.Revision, new() { Extensions = Bus("supply") }).State;
        Check(recovered.Units.Single(u => u.Id == resting.Id).Combatant.Health == 53, "actual turn settlement applies field supply");
        resting = resting with { Combatant = plain with { Health = 50 } };
        recoveryWorld = fixture with { Units = [fixture.Units[0], resting,
            friend with { Cell = 5, Combatant = Actor("healing_flag") }] };
        recovered = WorldTurns.EndTurn(recoveryWorld, recoveryWorld.Revision, new() { Extensions = Bus("healing_flag") }).State;
        Check(recovered.Units.Single(u => u.Id == resting.Id).Combatant.Health == 52, "actual friendly aura recovery");

        var river = new MovementCell { RiverEdges = 1, TerrainCost = 3 };
        var actor = new MovementActor { FullBudget = 6, Remaining = 6 };
        Check(Movement.EntryCost(new(), river, 0, actor, new()) == 6
            && Movement.EntryCost(new(), river, 0, actor with { IgnoreRivers = true }, new()) == 3, "hydrology only waives river full-budget cost");
        Check(Movement.EntryCost(new(), river with { Sea = true }, 0, actor with { IgnoreRivers = true }, new()) == null,
            "hydrology does not enable sea entry");
        Check(Movement.EntryCost(new(), river with { Sea = true }, 0, actor with { IgnoreRivers = true, Transport = true }, new()) == 6,
            "hydrology retains embarkation budget");
        var mover = buffed with { Combatant = Actor("hydrology"), RemainingMovement = 6 };
        var movementWorld = world with { Units = [mover], Cells = world.Cells.Select(c => c with { Terrain = c.Terrain with { RiverEdges = 63 } }).ToArray() };
        var reach = WorldActions.Reachable(movementWorld, mover.Id, new() { Extensions = Bus("hydrology") });
        Check(reach.Any(p => p.Key != mover.Cell && p.Value.Remaining == 3), "actual move range inherits hydrology");
        var reverse = Movement.DistancesTo(new HexMap(3, 3), movementWorld.Cells.Select(c => c.Terrain).ToArray(), [4],
            actor with { IgnoreRivers = true }, new());
        Check(reverse.Any(p => p.Key != 4 && p.Value == 3), "directed AI reverse search retains hydrology");

        var instructor = Actor("instructor");
        Check(SkillPresets.TrainingCost(instructor, new(100, 10, 30), Bus("instructor")) == new Resources(90, 9, 27), "training discounts all resources");
        Check(SkillPresets.Experience(instructor, 13, Bus("instructor")) == 26, "instructor doubles unit experience");
        var trainer = mover with { CommanderId = "trainer", Combatant = instructor, Veterancy = "0", Support = new() { FoodConsumption = 10 } };
        var trainingWorld = fixture with { Units = [fixture.Units[0], trainer], Commanders = [new() { Id = "trainer", Owner = "winner", MaximumTrainingLevel = 1 }],
            Factions = fixture.Factions.Select(f => f with { Resources = new(1000, 1000, 1000) }).ToArray() };
        var training = new TrainingRules { Extensions = Bus("instructor"), Stages = [new("0", 100), new("1", null)] };
        Check(WorldImprovements.TrainingCost(trainingWorld, trainer.Id, training) == new Resources(90, 0, 27), "actual training quote");
        var trained = WorldImprovements.Train(trainingWorld, trainingWorld.Revision, trainer.Id, training).State;
        Check(trained.Factions.Single(f => f.Id == "winner").Resources == new Resources(910, 1000, 973), "actual training debit matches quote");

        double Damage(string name, Combatant? target = null, bool counter = false, int distance = 1, string category = "infantry") =>
            SkillPresets.Damage(Actor(name, category), target ?? plain, 100, counter, distance, Bus(name), new(1));
        Check(Math.Abs(Damage("anti_cavalry", plain with { Profile = plain.Profile with { Category = "cavalry" } }) - 110) < .001,
            "target type bonus");
        Check(Damage("anti_cavalry") == 100, "unmatched target has no bonus");
        Check(Math.Abs(Damage("crossfire", counter: true) - 110) < .001 && Damage("crossfire") == 100, "crossfire is retaliation only");
        Check(Math.Abs(Damage("artillery_close", category: "artillery") - 110) < .001
            && Damage("artillery_close", category: "artillery", distance: 2) == 100 && Damage("artillery_close") == 100, "artillery distance and type restrictions");
        Check(Math.Abs(Damage("reckless") - 110) < .001 && Damage("reckless", counter: true) == 90, "reckless attack/counter distinction");
        Check(SkillPresets.Damage(plain, Actor("arrogant"), 100, false, 1, Bus("arrogant"), new(1)) == 105, "arrogant increases incoming damage by five percent");
        Check(SkillPresets.TargetScore(Actor("arrogant"), 20, Bus("arrogant")) == 30, "arrogant changes AI target score");
        var aiWorld = fixture with { Units = [buffed with { Combatant = plain, RemainingMovement = 6 },
            fixture.Units[0] with { Cell = 5, Combatant = Actor("arrogant") }] };
        var aiRules = new WorldAiRules { Movement = new() { Extensions = Bus("arrogant") }, Tactics = LegacyAiTactics.Rules(),
            ExperienceLevels = new Dictionary<string, int> { ["0"] = 0 } };
        var preferred = WorldAi.StrikeCandidates(aiWorld, buffed.Id, aiRules).Single();
        var unmodified = WorldAi.StrikeCandidates(aiWorld, buffed.Id, aiRules with { Movement = aiRules.Movement with { Extensions = null } }).Single();
        Check(preferred.Score > unmodified.Score && preferred.Action.TargetId == fixture.Units[0].Id,
            "actual AI legal strike candidate inherits arrogant target priority");
        var careless = Bus("careless", all.Skills["preset.careless"].Preset! with { ChancePercent = 100 });
        Check(SkillPresets.Damage(plain, Actor("careless"), 100, false, 1, careless, new(1)) == 200, "careless doubles the selected hit");
        var aged = Bus("aged", all.Skills["preset.aged"].Preset! with { DefensePenalty = 1000 });
        var old = SkillPresets.OwnCombat(Actor("aged") with { DefenseBonus = 2, Armor = 4 }, aged);
        Check(old.DefenseBonus == 0 && old.Armor == 0, "aged clamps total defense to zero");
        var baseRules = new CombatRules();
        var baselineHit = Ew4Combat.Calculate(plain, plain, 1, new(123), baseRules);
        Check(baselineHit == Ew4Combat.Calculate(plain, plain, 1, new(123), baseRules with { Extensions = all }), "unbound presets preserve combat and RNG");
        var surprise = Bus("surprise", all.Skills["preset.surprise"].Preset! with { ChancePercent = 100 });
        Check(!Ew4Combat.Calculate(Actor("surprise"), plain, 1, new(123), baseRules with { Extensions = surprise }).Counterattack,
            "surprise suppresses actual retaliation");

        var mastery = Bus("tactical_mastery", all.Skills["preset.tactical_mastery"].Preset! with { ChancePercent = 100 });
        var fighter = buffed with { Combatant = Actor("tactical_mastery"), RemainingMovement = 6 };
        var enemy = fixture.Units[0] with { Cell = 5, Combatant = plain };
        var battleWorld = fixture with { Units = [fighter, enemy, enemy with { Id = "reserve", Cell = 0 }] };
        var battle = new WorldBattleRules { Combat = new() { Extensions = mastery }, ResolveIgnition = false, RecalculateLocalMorale = false,
            KillMoraleProbability = 0, SuppressionProbability = 0, KillDialogueProbability = 0 };
        byte[] bytes = WorldSave.Encode(battleWorld);
        var preview = WorldBattle.Preview(battleWorld, battleWorld.Revision, fighter.Id, enemy.Id, battle);
        Check(bytes.SequenceEqual(WorldSave.Encode(battleWorld)), "preview does not consume extra-attack use or RNG");
        var teacherWorld = battleWorld with { Units = battleWorld.Units.Select(u => u.Id == fighter.Id
            ? u with { Combatant = Actor("instructor") } : u).ToArray() };
        var ordinaryWorld = teacherWorld with { Units = teacherWorld.Units.Select(u => u.Id == fighter.Id
            ? u with { Combatant = plain } : u).ToArray() };
        var teacherBattle = battle with { Combat = battle.Combat with { Extensions = Bus("instructor") } };
        var teacherResult = WorldBattle.Attack(teacherWorld, teacherWorld.Revision, fighter.Id, enemy.Id, teacherBattle).State;
        var ordinaryResult = WorldBattle.Attack(ordinaryWorld, ordinaryWorld.Revision, fighter.Id, enemy.Id, teacherBattle).State;
        Check(teacherResult.Units.Single(u => u.Id == fighter.Id).Experience == 2 * ordinaryResult.Units.Single(u => u.Id == fighter.Id).Experience,
            "actual battle awards doubled unit experience");
        var first = WorldBattle.Attack(battleWorld, battleWorld.Revision, fighter.Id, enemy.Id, battle).State;
        Check(!first.Units.Single(u => u.Id == fighter.Id).Acted && first.Units.Single(u => u.Id == fighter.Id).RemainingMovement == 0,
            "mastery grants an attack, not a movement refill");
        var restored = WorldSave.Decode(WorldSave.Encode(first), first.ContentRevision);
        var second = WorldBattle.Attack(restored, restored.Revision, fighter.Id, enemy.Id, battle).State;
        Check(second.Units.Single(u => u.Id == fighter.Id).Acted && second.Factions.Single(f => f.Id == "winner").TurnUses.Count == 1,
            "one success per owner turn survives save/load");
        var notes = new List<WorldNotice>();
        var cavalry = SkillPresets.AfterAttack(battleWorld, fighter.Id, true, mastery, notes);
        Check(ReferenceEquals(cavalry, battleWorld) && notes.Count == 0, "cavalry kill retention does not also trigger mastery");
        var rearmed = second with { Units = second.Units.Select(u => u with { Acted = false }).ToArray(),
            Factions = second.Factions.Select(f => f with { TurnUses = new Dictionary<string, int>() }).ToArray() };
        Check(!SkillPresets.AfterAttack(rearmed, fighter.Id, false, mastery, notes).Units.Single(u => u.Id == fighter.Id).Acted,
            "next owner turn can grant again");
        var enemyTurn = WorldTurns.EndTurn(second, second.Revision, new() { Extensions = mastery }).State;
        var ownerTurn = WorldTurns.EndTurn(enemyTurn, enemyTurn.Revision, new() { Extensions = mastery }).State;
        Check(ownerTurn.ActiveFaction == "winner" && ownerTurn.Factions.Single(f => f.Id == "winner").TurnUses.Count == 0,
            "actual next owner turn clears saved success allowance");

        foreach (var type in new[] { "unknown", "instructor" })
            Reject(() => SkillPresets.Validate(new() { Id = "bad.skill", Preset = new() { Type = type, ChancePercent = 101 } }, 3), "invalid type/parameter");
        Reject(() => SkillPresets.Validate(new() { Id = "bad.skill", Preset = new() { Type = "hydrology", DamageBonusPercent = 10 } }, 3), "wrong preset parameter");
        Reject(() => SkillPresets.Validate(new() { Id = "bad.skill", Preset = new() { Type = "anti_unit", TargetCategories = [] } }, 3), "empty target categories");
        Reject(() => SkillPresets.Validate(new() { Id = "bad.skill", Preset = new() { Type = "hydrology" } }, 2), "API 2 preset");
        Reject(() => SkillPresets.Validate(new() { Id = "bad.skill", Preset = new() { Type = "hydrology" }, Effects = [new()] }, 3), "mixed preset/effects");
        Reject(() => ExtensionLoader.ParseJson<ExtensionSkill[]>(Encoding.UTF8.GetBytes("[{\"id\":\"bad.skill\",\"preset\":{\"type\":\"hydrology\",\"typo\":true}}]")), "unknown JSON field");
        Reject(() => ExtensionLoader.ParseJson<ExtensionSkill[]>(Encoding.UTF8.GetBytes("[{\"id\":\"bad.skill\",\"preset\":{\"type\":\"surprise\",\"chancePercent\":\"10\"}}]")), "string percentage");
        const string definitionsPath = "rewrite/definitions/preset-skills.json";
        var definitions = files[definitionsPath];
        foreach (string item in new[] { "ew4.item.13", "ew4.item.999999" })
        {
            files[definitionsPath] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(definitions).Replace("ew4.item.7", item, StringComparison.Ordinal));
            Reject(() => ExtensionLoader.Load(Read), "invalid item reference " + item);
        }
        files[definitionsPath] = definitions;
        string xmlPath = "original/def_item.xml";
        var xml = System.Xml.Linq.XDocument.Parse(Encoding.UTF8.GetString(Read(xmlPath)));
        var drum = xml.Root!.Elements("item").Single(e => (int?)e.Attribute("id") == 7);
        drum.SetAttributeValue("function", 9); drum.SetAttributeValue("value", 2);
        files[xmlPath] = Encoding.UTF8.GetBytes(xml.ToString());
        var changedItem = ExtensionLoader.Load(Read).Bus.Skills["preset.item_reference"].Preset!.EquipmentEffects!;
        Check(changedItem.MovementBonus == 2 && !changedItem.FullAttackRolls, "item references actual Mod XML rather than a built-in hardcoded table");
        files.Remove(xmlPath);
        const string manifestPath = "rewrite/extension.json";
        var manifestBytes = files[manifestPath];
        var manifest = System.Text.Json.Nodes.JsonNode.Parse(manifestBytes)!;
        manifest["equipmentSettings"] = "rewrite/definitions/item-settings.json";
        files[manifestPath] = Encoding.UTF8.GetBytes(manifest.ToJsonString());
        files["rewrite/definitions/item-settings.json"] = Encoding.UTF8.GetBytes("[{\"id\":7,\"movementBonus\":3}]");
        var numericItem = ExtensionLoader.Load(Read).Bus.Skills["preset.item_reference"].Preset!.EquipmentEffects!;
        Check(numericItem.MovementBonus == 3 && !numericItem.FullAttackRolls, "item references actual numeric equipment settings");
        files[manifestPath] = manifestBytes; files.Remove("rewrite/definitions/item-settings.json");
        var content = new ClientContent(Read, ["conquest1"]);
        Check(content.Catalogs.Runtime.Commanders[1].Definition.SkillSlots.Any(s => s.Id == "preset.instructor"), "commander call example reaches runtime catalog");
        Check(content.Catalogs.Runtime.Items[8].SkillSlots!.Any(s => s.Id == "preset.drum"), "item call example reaches runtime equipment");
        Check(content.Extensions.UnitBindings.Any(b => b.Skills!.Any(s => s.Id == "preset.crossfire")), "unit call example is registered");
        Check(content.Catalogs.Runtime.Profiles["ew4.unit.fra.line_infantry.0"].Profile.SkillSlots.Any(s => s.Id == "preset.crossfire"),
            "unit call example reaches actual profile");
        string profileDirectory = Path.Combine(root, "build/r-skill-presets-20261204/qa/client-" + Guid.NewGuid().ToString("N"));
        var host = new ClientGame(content, profileDirectory);
        using var response = JsonDocument.Parse(host.Dispatch("/api/headquarters", "{}"));
        Check(response.RootElement.GetProperty("ok").GetBoolean(), "real headquarters request");
        var napoleon = response.RootElement.GetProperty("data").GetProperty("definitions").EnumerateArray()
            .Single(d => d.GetProperty("id").GetString() == "ew4.commander.1");
        var instructorView = napoleon.GetProperty("skills").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "preset.instructor");
        Check(instructorView.GetProperty("description").GetString()!.Contains("10%", StringComparison.Ordinal),
            "actual client skill explanation uses configured preset parameters");
        return checks;
    }
}
