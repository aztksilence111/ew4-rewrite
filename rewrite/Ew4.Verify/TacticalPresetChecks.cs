using System.Text;
using System.Text.Json;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Persistence;

internal static class TacticalPresetChecks
{
    public static int Run(string root)
    {
        int checks = 0;
        void Check(bool ok, string label) { checks++; if (!ok) throw new Exception("Tactical presets: " + label); }
        void Reject(Action action, string label) {
            try { action(); } catch (Exception e) when (e is RuleViolation or JsonException) { checks++; return; }
            throw new Exception("Tactical presets accepted " + label);
        }
        string example = Path.Combine(root, "rewrite/mod-kit/examples/tactical-presets");
        var files = Directory.EnumerateFiles(example, "*.json", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(example, p).Replace('\\', '/'), File.ReadAllBytes);
        byte[] Read(string p) => files.TryGetValue(p, out var b) ? b : File.ReadAllBytes(Path.Combine(root,
            p.StartsWith("data/") ? "rewrite/data/legacy/" + p[5..] : "rewrite/data/" + p));
        var loaded = ExtensionLoader.Load(Read);
        var bus = loaded.Bus;
        Check(bus.Skills.Count == 4 && bus.OrdersEnabled && bus.PresetRangeEnabled && bus.PresetContinuationEnabled, "one definition per composed skill");
        Check(bus.Skills["example.breakthrough"].NativeEffects.Count == 1 && bus.Skills["example.breakthrough"].Order?.Additional.Length == 1,
            "native and two presets compose in one skill");
        var fixture = WorldChecks.Example();
        Combatant Actor(params string[] skills) => fixture.Units[1].Combatant with {
            SkillSlots = skills.Select((id, i) => new SkillSlot(id, "unit.test." + i)).ToArray(),
            Profile = fixture.Units[1].Combatant.Profile with { AttackBands = [new(50, 5), new(0, 1)] }
        };
        var source = fixture.Units[1] with { Id = "source", Cell = 4, Combatant = Actor("example.layered_command", "example.cohesion", "example.pursuit") };
        var friend = fixture.Units[1] with { Id = "friend", Cell = 5, Combatant = Actor() with { Health = 20 }, RemainingMovement = 6 };
        var foe = fixture.Units[0] with { Cell = 2, Combatant = Actor() };
        var w = fixture with { Units = [foe, source, friend] };
        var combat = CommandOrders.Resolve(w, friend, foe, true, bus);
        Check(combat.Attack == .15 && combat.CounterDefense == .15 && combat.FullStrength, "layered components retain simultaneous different channels");
        Check(Ew4Combat.AttackCount(friend.Combatant with { OrderCombat = combat }) == 5, "full strength actual attack count");
        Check(CommandOrders.MaximumRange(w, friend, bus) == 2, "range aura includes current nearby recipient");
        var distant = friend with { Cell = 0 };
        var far = w with { Units = [foe, source with { Cell = 8 }, distant] };
        Check(CommandOrders.MaximumRange(far, distant, bus) == 1, "leaving range removes bonus immediately");
        Check(CommandOrders.MaximumRangeAt(far, distant, 7, bus) == 2, "AI projected endpoint gains nearby range support");
        Check(CommandOrders.MaximumRange(w with { Units = [foe, source, friend with { Transport = true }] }, friend with { Transport = true }, bus) == 1,
            "transported troops do not receive support");
        var commanded = friend with { CommanderId = "named" };
        Check(!CommandOrders.Resolve(w with { Units = [foe, source, commanded] }, commanded, foe, true, bus).FullStrength, "uncommanded selector excludes officers");
        var start = CommandOrders.StartTurn(w, "winner", bus);
        Check(start.Units.Single(u => u.Id == friend.Id).Combatant.Health == 28, "turn recovery uses larger flat/percent amount");
        Check(WorldSave.Encode(start).SequenceEqual(WorldSave.Encode(CommandOrders.StartTurn(start, "winner", bus))), "repeated start does not duplicate recovery");
        var mover = friend with { Combatant = Actor("example.breakthrough"), Cell = 4 };
        var moving = fixture with { Units = [foe, mover] };
        var moveStart = CommandOrders.StartTurn(moving, "winner", bus);
        Check(moveStart.Units.Single(u => u.Id == mover.Id).RemainingMovement == 8, "start support changes actual move budget");

        var rules = new WorldBattleRules { Combat = new() { Extensions = bus }, ResolveIgnition = false,
            RecalculateLocalMorale = false, KillMoraleProbability = 0, SuppressionProbability = 0, KillDialogueProbability = 0 };
        var fighter = mover with { RemainingMovement = 4, MovedThisTurn = true };
        var target = foe with { Cell = 5, Combatant = Actor() with { Health = 100 } };
        var fight = fixture with { Units = [fighter, target, foe with { Id = "reserve", Cell = 0 }] };
        byte[] input = WorldSave.Encode(fight);
        WorldBattle.Preview(fight, fight.Revision, fighter.Id, target.Id, rules);
        Check(input.SequenceEqual(WorldSave.Encode(fight)), "preview leaves counters and RNG untouched");
        var first = WorldBattle.Attack(fight, fight.Revision, fighter.Id, target.Id, rules).State;
        var a = first.Units.Single(u => u.Id == fighter.Id);
        Check(!a.Acted && a.RemainingMovement == 6 && a.AttackedThisTurn && a.MovedThisTurn, "full extra action restores both budgets while retaining history");
        Check(first.Factions.Single(f => f.Id == "winner").TurnUses["preset.full_action." + a.Id] == 1, "actual attack consumes allowance");
        var restored = WorldSave.Decode(WorldSave.Encode(first), first.ContentRevision);
        Check(restored.Factions.Single(f => f.Id == "winner").TurnUses.SequenceEqual(first.Factions.Single(f => f.Id == "winner").TurnUses), "save retains action allowance");
        var spent = restored with { Units = restored.Units.Select(u => u.Id == a.Id ? u with { Acted = true, RemainingMovement = 0 } : u).ToArray() };
        Check(CommandOrders.PresetContinuation(fight, spent, fighter.Id, target.Id, false, bus, []).Units.Single(u => u.Id == a.Id).Acted,
            "same turn reloading cannot replenish action allowance");
        var enemyTurn = WorldTurns.EndTurn(first, first.Revision, new() { Extensions = bus }).State;
        var ownerTurn = WorldTurns.EndTurn(enemyTurn, enemyTurn.Revision, new() { Extensions = bus }).State;
        Check(ownerTurn.ActiveFaction == "winner" && ownerTurn.Factions.Single(f => f.Id == "winner").TurnUses.Count == 0,
            "actual owner turn resets shared preset allowances");

        var killTarget = target with { Combatant = Actor() with { Health = 1 } };
        var killFriend = friend with { Cell = 7 };
        var killWorld = fixture with { Units = [source, killFriend, killTarget, foe with { Id = "reserve", Cell = 0 }] };
        var killed = WorldBattle.Attack(killWorld, killWorld.Revision, source.Id, killTarget.Id, rules).State;
        Check(killed.Units.All(u => u.Id != killTarget.Id) && killed.Units.Single(u => u.Id == friend.Id).Combatant.Health == 30,
            "actual main-target kill heals the selected neighbor");
        Check(killed.Units.Single(u => u.Id == friend.Id).Morale.Effective == 1, "different battle components both apply after the same kill");
        var savedKill = WorldSave.Decode(WorldSave.Encode(killed), killed.ContentRevision);
        var secondBefore = savedKill with { Units = savedKill.Units.Append(killTarget).ToArray() };
        var secondKill = CommandOrders.AfterBattle(secondBefore, savedKill, source.Id, killTarget.Id, bus);
        Check(secondKill.Units.Single(u => u.Id == friend.Id).Combatant.Health == 30, "battle recovery cap survives reload and repeated kills");

        var rangeActor = friend with { Cell = 7, Combatant = Actor(), RemainingMovement = 6 };
        var rangeEnemy = target with { Cell = 2 };
        var rangeWorld = fixture with { Units = [source, rangeActor, rangeEnemy, foe with { Id = "reserve", Cell = 0 }] };
        var rangePreview = WorldBattle.Preview(rangeWorld, rangeWorld.Revision, rangeActor.Id, rangeEnemy.Id, rules);
        Check(rangePreview.Attacker == rangeActor.Id, "actual attack accepts extended range");

        // Primary target kill, conditional recipient and shared counters across multiple providers.
        var high = friend with { Combatant = Actor() with { Morale = 1 }, Morale = MoraleState.Set(1, false), Cell = 5 };
        var victim = target with { Id = "victim", Cell = 2, Combatant = Actor() with { Health = 1 } };
        var before = fixture with { Units = [source, high, victim, foe with { Id = "reserve", Cell = 0 }] };
        var after = before with { Units = before.Units.Where(u => u.Id != victim.Id).Select(u => u.Id == high.Id
            ? u with { Acted = true, RemainingMovement = 0, AttackedThisTurn = true } : u).ToArray() };
        var continued = CommandOrders.PresetContinuation(before, after, high.Id, victim.Id, false, bus, []);
        Check(!continued.Units.Single(u => u.Id == high.Id).Acted && continued.Units.Single(u => u.Id == high.Id).RemainingMovement == 6,
            "aura kill continuation restores attack and preserves remaining movement");
        var lowBefore = before with { Units = before.Units.Select(u => u.Id == high.Id ? u with { Morale = new(0) } : u).ToArray() };
        Check(CommandOrders.PresetContinuation(lowBefore, after, high.Id, victim.Id, false, bus, []).Units.Single(u => u.Id == high.Id).Acted,
            "high morale recipient condition is checked");
        Check(CommandOrders.PresetContinuation(before, after, high.Id, victim.Id, true, bus, []).Factions.All(f => f.TurnUses.Count == 0),
            "native cavalry continuation consumes no preset charge");
        var spentAgain = continued with { Units = continued.Units.Select(u => u.Id == high.Id ? u with { Acted = true } : u).ToArray() };
        Check(CommandOrders.PresetContinuation(before, spentAgain, high.Id, victim.Id, false, bus, []).Units.Single(u => u.Id == high.Id).Acted,
            "multiple providers cannot reset shared recipient cap");

        foreach (string type in new[] { "movement_support", "combat_support", "range_support", "full_strength", "extra_action", "kill_continuation",
            "recovery_support", "morale_support", "battle_recovery", "battle_morale" })
            Check(bus.Skills.Values.SelectMany(SkillPresets.Components).Any(p => p.Type == type), "example covers " + type);
        Reject(() => SkillPresets.Validate(new() { Id = "bad", Presets = [new() { Type = "extra_action", PerTurn = 7 }] }, 3), "action limit");
        Reject(() => SkillPresets.Validate(new() { Id = "bad", Presets = [new() { Type = "extra_action", Bonus = new() { Heal = 10 } }] }, 3), "irrelevant bonus");
        Reject(() => SkillPresets.Validate(new() { Id = "bad", Preset = new() { Type = "hydrology" }, Presets = [new() { Type = "extra_action" }] }, 3), "two competing composition inputs");
        Reject(() => SkillPresets.Validate(new() { Id = "bad", Presets = [new() { Type = "range_support", Conditions = ["enemy_infantry"] }] }, 3), "enemy-dependent range");
        Reject(() => SkillPresets.Validate(new() { Id = "bad", Presets = [new() { Type = "combat_support", Recipients = new() { Conditions = ["typo"] } }] }, 3), "unknown selector");
        Reject(() => SkillPresets.Validate(new() { Id = "bad", Presets = [new() { Type = "extra_action" }] }, 2), "API 2 composition");
        Reject(() => ExtensionLoader.ParseJson<ExtensionSkill[]>(Encoding.UTF8.GetBytes("[{\"id\":\"bad\",\"presets\":[{\"type\":\"extra_action\",\"perTurn\":\"1\"}]}]")), "string action count");
        var mixed = new ExtensionSkill { Id = "mixed", Presets = [new() { Type = "equipment", EquipmentEffects = new() { MovementBonus = 2 } },
            new() { Type = "crossfire", CounterattackBonusPercent = 20 }] };
        SkillPresets.Validate(mixed, 3);
        var mixedBus = new RuleEventBus(new Dictionary<string, ExtensionSkill> { [mixed.Id] = mixed });
        Check(mixedBus.MovementBudget(Actor("mixed")) == 8 && SkillPresets.Damage(Actor("mixed"), Actor(), 100, true, 1, mixedBus, new(1)) == 120,
            "existing preset types compose with each other");
        foreach (string category in new[] { "infantry", "cavalry", "artillery", "naval", "fort" })
        foreach (string type in new[] { "extra_action", "kill_continuation" })
        {
            var definition = new ExtensionSkill { Id = "test.continue", Presets = [new() { Type = type, PerTurn = 2,
                Source = new() { Categories = [category] } }] };
            SkillPresets.Validate(definition, 3);
            definition = TacticalSkillPresets.Compile(definition);
            var testBus = new RuleEventBus(new Dictionary<string, ExtensionSkill> { [definition.Id] = definition });
            var testActor = fighter with { Combatant = Actor(definition.Id) with {
                Profile = Actor().Profile with { Category = category, Movement = category == "fort" ? 0 : 6 } }, RemainingMovement = category == "fort" ? 0 : 4 };
            var original = fixture with { Units = [testActor, victim, foe with { Id = "reserve", Cell = 0 }] };
            var current = original with { Units = original.Units.Where(u => u.Id != victim.Id).Select(u => u.Id == testActor.Id
                ? u with { Acted = true, RemainingMovement = 0, AttackedThisTurn = true } : u).ToArray() };
            for (int use = 0; use < 3; use++)
            {
                current = current with { Units = current.Units.Select(u => u.Id == testActor.Id ? u with { Acted = true, RemainingMovement = 0 } : u).ToArray() };
                current = CommandOrders.PresetContinuation(original, current, testActor.Id, victim.Id, false, testBus, []);
                var actual = current.Units.Single(u => u.Id == testActor.Id);
                Check(actual.Acted == (use == 2), category + "/" + type + " limit " + use);
                if (use < 2) Check(actual.RemainingMovement == (category == "fort" ? 0 : type == "extra_action" ? 6 : 4), category + "/" + type + " movement");
                current = WorldSave.Decode(WorldSave.Encode(current), current.ContentRevision);
            }
        }
        string automatic = SkillPresets.Description(new() { Type = "combat_support", Source = new() { Categories = ["infantry"], MinHealth = .5 },
            Recipients = new() { Categories = ["artillery"], Radius = 2, Count = 32, Conditions = ["no_commander"] }, Bonus = new() { CounterDefense = .2 } });
        Check(automatic.Contains("生命至少50%") && automatic.Contains("无将领") && automatic.Contains("机动炮兵") && automatic.Contains("20%"),
            "automatic description states configured conditions and actual channels");
        Reject(() => SkillPresets.Description(new() { Type = "combat_support", Conditions = ["two_flanking"] }), "complex condition requires authored description");
        return checks;
    }
}
