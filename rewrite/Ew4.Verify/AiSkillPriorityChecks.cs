using System.Text.Json;
using Ew4.Core;
using Ew4.Persistence;

internal static class AiSkillPriorityChecks
{
    // Facts() uses this lookup only during ordinary planning, not rule validation.
    private sealed class PlanningProbe : Dictionary<string, int>, IReadOnlyDictionary<string, int>
    {
        internal int Lookups;
        bool IReadOnlyDictionary<string, int>.TryGetValue(string key, out int value)
        { Lookups++; return TryGetValue(key, out value); }
    }

    internal static int Run()
    {
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) throw new InvalidOperationException("AI skill priority: " + label); }
        var fixture = WorldChecks.Example();
        var profile = fixture.Units[1].Combatant.Profile with { Grade = "0", MaximumRange = 2 };
        var heal = new ExtensionSkill { Id = "probe.heal", Kind = "active", Cooldown = 3, EndsAction = false,
            Order = new() { Mode = "heal", Recipients = new() { Radius = 2, Count = 1, Conditions = ["damaged"] }, Bonus = new() { Heal = 15 } } };
        var passive = new ExtensionSkill { Id = "probe.passive", Order = new() { Event = "start", Bonus = new() { Heal = 1 } } };
        var maneuver = new ExtensionSkill { Id = "probe.maneuver", Kind = "active", EndsAction = false, Maneuver = new(), Cooldown = 6 };
        var followup = new ExtensionSkill { Id = "probe.followup", Order = new() { Plan = "choose", Event = "morale",
            Recipients = new() { Radius = 2, Conditions = ["damaged"] } } };
        var bus = new RuleEventBus(new[] { heal, passive, maneuver, followup }.ToDictionary(s => s.Id));
        var actor = fixture.Units[1] with { Id = "source", Cell = 4, RemainingMovement = 6,
            Combatant = new() { Profile = profile, Health = 100, SkillSlots = [new(heal.Id, "heal")] } };
        var recipient = actor with { Id = "recipient", Cell = 5, Combatant = actor.Combatant with { Health = 40, SkillSlots = [] } };
        var enemy = fixture.Units[0] with { Cell = 0, Combatant = actor.Combatant with { SkillSlots = [] } };
        var world = fixture with { Units = [actor, recipient, enemy],
            Factions = fixture.Factions.Select(f => f with { Human = f.Id != actor.Owner }).ToArray() };
        var probe = new PlanningProbe { ["0"] = 0 };
        var ai = new WorldAiRules { Tactics = LegacyAiTactics.Rules(), ExperienceLevels = probe, Movement = new() { Extensions = bus } };
        var production = new WorldProductionRules();
        var turns = new WorldTurnRules { Extensions = bus };
        var battle = new WorldBattleRules { Combat = new() { Extensions = bus } };
        WorldState Bind(WorldState w, ExtensionSkill? skill, bool trait = false) => w with {
            Units = w.Units.Select(u => u.Id == actor.Id ? u with { Combatant = u.Combatant with {
                SkillSlots = skill == null || trait ? [] : [new(skill.Id, "bound")],
                Profile = profile with { Traits = trait && skill != null ? [skill.Id] : [] } } } : u).ToArray() };
        WorldChange Compare(WorldState w, string label)
        {
            byte[] before = WorldSave.Encode(w);
            var expected = WorldAi.ExecuteStep(w, WorldAi.PlanStep(w, ai, production, turns), ai, production, turns, battle);
            var actual = WorldAi.ExecuteNextStep(w, ai, production, turns, battle);
            Check(JsonSerializer.Serialize(actual) == JsonSerializer.Serialize(expected), label + ": actions, events, state and both RNG streams match split execution");
            Check(before.SequenceEqual(WorldSave.Encode(w)), label + ": input unchanged");
            return actual;
        }
        probe.Lookups = 0;
        var early = WorldAi.ExecuteNextStep(world, ai, production, turns, battle);
        Check(probe.Lookups == 0 && early.State.Units.Single(u => u.Id == recipient.Id).Combatant.Health == 55,
            "usable skill heals before any ordinary unit scoring");
        Check(early.State.AiRandomState == world.AiRandomState && early.State.RandomState == world.RandomState,
            "discarded production draws do not leak into either RNG");
        using (var metrics = RuleMetrics.Begin())
        {
            var measured = WorldAi.ExecuteNextStep(world, ai, production, turns, battle);
            var counts = metrics.Counts();
            Check(counts.GetValueOrDefault("ai.skillsExecuted") == 1 && counts.GetValueOrDefault("ai.normalPlans") == 0,
                "sample records a skill without inventing ordinary planning work");
            Check(counts.GetValueOrDefault("ai.skillUnits") == 2 && counts.GetValueOrDefault("ai.skillCandidates") == 1,
                "sample counts actual current-faction bindings");
            Check(metrics.Snapshot().ContainsKey("ai.step.max") && counts.GetValueOrDefault("world.validate.calls") > 0,
                "sample includes maximum step and actual full validations");
            Check(WorldSave.Encode(measured.State).SequenceEqual(WorldSave.Encode(early.State)), "sampling preserves state and both random streams");
        }
        Check(RuleMetrics.Measure("disabled") == null, "rule metrics stop with the request");
        probe.Lookups = 0;
        Compare(world, "heal");
        Check(probe.Lookups > 0, "reference planning actually performs the scoring avoided by the early path");
        var both = world with { Units = world.Units.Select(u => u.Id != actor.Id ? u : u with {
            Combatant = u.Combatant with { SkillSlots = [new(maneuver.Id, "maneuver"), new(heal.Id, "heal")] } }).ToArray() };
        var ordered = Compare(both, "order before maneuver");
        Check(ordered.State.Units.Single(u => u.Id == recipient.Id).Combatant.Health == 55
            && ordered.State.Units.All(u => u.Maneuvers.Count == 0), "order priority preserved even when maneuver binding is first");
        var maneuvered = WorldAi.ExecuteNextStep(Bind(world, maneuver), ai, production, turns, battle);
        Check(maneuvered.State.Units.Count(u => u.Maneuvers.Count == 1) == 2, "maneuver still selects the eligible ally and caster");
        Check(WorldAi.SkillCandidates(Bind(world, null), bus).Count() == 0, "unbound active definitions create no candidates");
        Check(WorldAi.SkillCandidates(Bind(world, passive), bus).Count() == 0, "ordinary passive skills create no active candidates");
        Check(WorldAi.SkillCandidates(Bind(world, heal, trait: true), bus).Single().Skill.Id == heal.Id,
            "trait-granted active skill works without a general");
        Check(WorldAi.SkillCandidates(world with { ActiveFaction = enemy.Owner }, bus).Count() == 0,
            "another faction's bound skills create no candidates");
        foreach (ulong seed in new ulong[] { 0, 1, 1926, 0x12345678 })
        {
            var seeded = world with { AiRandomState = seed };
            Compare(Bind(seeded, null), "unbound " + seed);
            Compare(Bind(seeded, passive), "passive " + seed);
            Compare(Bind(seeded, heal, trait: true), "trait " + seed);
            Compare(Bind(seeded, maneuver), "maneuver " + seed);
            Compare(seeded with { ExtensionState = new Dictionary<string, long> { ["source/heal/ready"] = seeded.Round + 1 } }, "cooldown " + seed);
        }
        var pending = Bind(world, followup);
        pending = pending with { Units = pending.Units.Select(u => u.Id != actor.Id ? u : u with {
            Orders = [new(followup.Id, "bound", u.Id, u.Owner, u.CommanderId, pending.Round, u.Cell, Pending: true, Stage: -1)] }).ToArray() };
        Check(WorldAi.SkillCandidates(pending, bus).Single().Skill.Id == followup.Id, "pending passive choice survives filtering");
        var completed = Compare(pending, "passive followup");
        Check(completed.State.Units.Single(u => u.Id == actor.Id).Orders.All(g => !g.Pending), "pending passive choice completes");
        var dormantAi = ai with { NeutralCamps = [world.Factions.Single(f => f.Id == actor.Owner).Camp] };
        var dormant = WorldAi.ExecuteNextStep(world, dormantAi, production, turns, battle);
        Check(dormant.State.Units.Single(u => u.Id == recipient.Id).Combatant.Health == 40, "dormant faction does not cast");
        var plan = WorldAi.PlanStep(world, ai, production, turns);
        try { WorldAi.ExecuteStep(world with { AiRandomState = world.AiRandomState + 1 }, plan, ai, production, turns, battle); }
        catch (RuleViolation e) { Check(e.Code == "ai.step_stale_random", "split execution still rejects stale RNG"); return checks; }
        throw new InvalidOperationException("Stale plan accepted");
    }
}
