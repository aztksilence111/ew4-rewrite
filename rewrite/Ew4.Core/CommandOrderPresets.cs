using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public static partial class CommandOrders
{
    private static bool PresetBattleUse(ref WorldState w, UnitState source, ExtensionSkill skill, int branch, int limit)
    {
        var faction = w.Factions.Single(f => f.Id == source.Owner);
        string key = "preset.battle." + source.Id + "." + skill.Id + "." + branch;
        int used = faction.TurnUses.GetValueOrDefault(key);
        if (used >= limit) return false;
        var uses = faction.TurnUses.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal); uses[key] = used + 1;
        w = w with { Factions = w.Factions.Select(f => f.Id == source.Owner ? f with { TurnUses = uses } : f).ToArray() };
        return true;
    }
    private static (ExtensionSkill Skill, CommandOrder Rule) MergePresetCombat(IEnumerable<(ExtensionSkill Skill, CommandOrder Rule)> group)
    {
        var first = group.First(); var bonuses = group.Select(p => p.Rule.Bonus).ToArray();
        double Max(Func<OrderBonus, double> select) => bonuses.Max(select);
        return (first.Skill, first.Rule with { Bonus = new() {
            Attack = Max(b => b.Attack), Defense = Max(b => b.Defense), CounterAttack = Max(b => b.CounterAttack),
            CounterDefense = Max(b => b.CounterDefense), IgnoreTerrain = Max(b => b.IgnoreTerrain), IgnoreBuilding = Max(b => b.IgnoreBuilding),
            LowerAttack = bonuses.Max(b => b.LowerAttack), UpperAttack = bonuses.Max(b => b.UpperAttack),
            SuppressCounter = bonuses.Any(b => b.SuppressCounter), IgnoreEvasion = bonuses.Any(b => b.IgnoreEvasion),
            FullStrength = bonuses.Any(b => b.FullStrength)
        } });
    }

    // Current-position query shared by manual attacks, AI candidates and client target display.
    public static int MaximumRange(WorldState w, UnitState target, RuleEventBus? bus)
    {
        int bonus = 0;
        if (bus?.PresetRangeEnabled == true)
            foreach (var same in ApplicablePresetRules(w, target, bus).Where(p => p.Rule.Bonus.Range > 0).GroupBy(p => p.Skill.Id))
                bonus = checked(bonus + same.Max(p => p.Rule.Bonus.Range));
        return checked(target.Combatant.MaximumRange + bonus);
    }

    public static int MaximumRangeAt(WorldState w, UnitState target, int cell, RuleEventBus? bus) =>
        bus?.PresetRangeEnabled != true ? target.Combatant.MaximumRange
            : MaximumRange(w, cell == target.Cell ? target : target with { Cell = cell }, bus);

    private static IEnumerable<(ExtensionSkill Skill, CommandOrder Rule, UnitState Source)> ApplicablePresetRules(WorldState w, UnitState target, RuleEventBus bus)
    {
        var map = new HexMap(w.Width, w.Height);
        var nearby = PlanningScope.Queries(w)?.Nearby(map, target.Cell, bus.PresetMaximumRadius, true) ?? w.Units;
        foreach (var source in nearby.Where(s => s.Id != target.Id).Prepend(target).Where(s => (s.Owner == target.Owner || bus.PresetCrossFactionEnabled) && s.Combatant.ConstructionTurns == 0
            && w.Cells[s.Cell].Terrain.Active))
            foreach (var (skill, _, rule, _) in BoundRules(source, bus))
                if (rule.Event == "combat" && (skill.Preset != null || skill.Presets.Count > 0)
                    && Matches(w, source, source, rule.Source) && Matches(w, source, target, rule.Recipients)
                    && Distance(w, source.Cell, target.Cell) <= rule.Recipients.Radius)
                    yield return (skill, rule, source);
    }

    public static Combatant PresetRangeContext(WorldState w, UnitState target, Combatant value, RuleEventBus? bus)
    {
        int bonus = MaximumRange(w, target, bus) - target.Combatant.MaximumRange;
        return bonus == 0 ? value : value with {
            AttributeModifiers = (value.AttributeModifiers ?? new()) with { Range = checked((value.AttributeModifiers?.Range ?? 0) + bonus) }
        };
    }

    public static WorldState PresetContinuation(WorldState before, WorldState w, string attackerId, string defenderId,
        bool cavalryRetained, RuleEventBus? bus, List<WorldNotice> notices)
    {
        if (bus?.PresetContinuationEnabled != true || cavalryRetained || w.Outcome != BattleOutcome.Continue
            || Unit(w, attackerId) is not { } actor || !actor.Acted || actor.Owner != w.ActiveFaction
            || actor.Combatant.ConstructionTurns > 0 || actor.Morale.Effective == -3 || AttackLocked(w, actor)
            || Unit(before, attackerId) is not { } old || Unit(before, defenderId) is not { } enemy) return w;
        bool kill = Unit(w, defenderId) == null;
        var rules = ApplicablePresetRules(before, old, bus)
            .Where(p => p.Rule.Conditions.All(c => c == "kill" ? kill : CombatCondition(before, p.Source, old, enemy, c, true))).ToArray();
        var faction = w.Factions.Single(f => f.Id == actor.Owner);
        string killKey = "preset.kill_continuation." + actor.Id, fullKey = "preset.full_action." + actor.Id;
        int killLimit = rules.Where(p => p.Rule.Plan == "preset_kill_continuation").Select(p => p.Rule.Followup).DefaultIfEmpty().Max();
        int fullLimit = rules.Where(p => p.Rule.Plan == "preset_extra_action").Select(p => p.Rule.Followup).DefaultIfEmpty().Max();
        string? key = kill && faction.TurnUses.GetValueOrDefault(killKey) < killLimit ? killKey
            : faction.TurnUses.GetValueOrDefault(fullKey) < fullLimit ? fullKey : null;
        if (key == null) return w;
        var uses = faction.TurnUses.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        uses[key] = uses.GetValueOrDefault(key) + 1;
        int movement = key == killKey ? old.RemainingMovement : actor.ExtensionMovementLimit ?? bus.MovementBudget(actor.Combatant);
        // Preserve move locks, movement/attack history, reactivation stamps and all cooldowns.
        if (Get(w, actor, "move_lock") == Epoch(w, actor.Owner) + 1) movement = 0;
        w = Replace(w, actor with { Acted = false, RemainingMovement = movement });
        notices.Add(new(key == killKey ? "preset.kill_continuation" : "preset.full_action", actor.Id));
        return w with { Factions = w.Factions.Select(f => f.Id == actor.Owner ? f with { TurnUses = uses } : f).ToArray() };
    }
}
