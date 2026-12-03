using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public static partial class Ew4Combat
{
    private static float DamageFactor(Combatant source, Combatant target, string type, string fallback,
        bool retaliation, CombatRules rules, bool transportPenalty = true)
    {
        if (!source.Profile.DamageMultipliers.TryGetValue(type, out float factor)
            && !source.Profile.DamageMultipliers.TryGetValue(fallback, out factor))
            throw new RuleViolation("combat.multiplier_missing", $"{source.Profile.Id} -> {type}");
        if (transportPenalty && source.AtSea && source.Profile.Category != "naval" && !source.Has(Skill(17)) && !source.SeaImmunity) factor *= .8f;
        var skills = rules.LegacySkills ?? LegacySkillParameters.Default;
        if (type == "naval" && target.Has(Skill(16))) factor *= (float)NativeSkillComposition.Value(target, 16, "multiplier", skills.Multiplier(16));
        if (type == "fort" && source.Has(Skill(4))) factor *= (float)NativeSkillComposition.Value(source, 4, "multiplier", skills.Multiplier(4));
        if (source.Profile.HasTrait("siege_gun"))
        {
            if (type == "fort") factor *= 1.8f;
            else if (target.BuildingKind != null &&
                (retaliation && rules.LegacySiegeRetaliationBuildingType ? source.BuildingKind : target.BuildingKind) != "farmland") factor *= 1.4f;
        }
        if (source.Profile.HasTrait("coastal_gun"))
        {
            if (type == "naval") factor += factor;
            else if (!target.AtSea) factor *= .5f;
        }
        return factor;
    }

    private static (double Basis, double Outgoing) TypedOutgoingDamage(Combatant source, Combatant target, int raw,
        float evasion, bool retaliation, CombatRules rules, Ew4Random random, int distance)
    {
        var policy = target.Profile.TypeRules!;
        var branches = new List<(string Type, double Basis, double Damage, bool Matched)>();
        float transport = source.AtSea && source.Profile.Category != "naval" && !source.Has(Skill(17)) && !source.SeaImmunity ? .8f : 1f;
        foreach (var type in policy.Types.Where(t => policy.Counters.Mode != "primary" || policy.IsPrimary(t.Id)))
        {
            float factor = DamageFactor(source, target, type.Id, type.DamageCategory, retaliation, rules, false);
            double basis = Math.Max(rules.MinimumDamage, checked((int)(raw * (factor * transport * (1f - evasion)))));
            double damage = basis;
            bool matched = factor != 1;
            if (rules.Extensions is { } bus)
            {
                damage = bus.ModifyFiltered("combat.modify_damage", "damage_multiplier", damage, source, target, random, distance, true, targetType: type.Id);
                damage = bus.ModifyFiltered("combat.modify_damage", "damage_add", damage, source, target, random, distance, true, targetType: type.Id);
                matched |= damage != basis;
            }
            branches.Add((type.Id, basis, damage, matched));
        }
        var selected = policy.CounterScope == "all" ? branches
            : branches.Where(b => b.Matched).ToList();
        // With no type counter, neutral damage is applied once, even for sum.
        if (selected.Count == 0) selected.Add(branches.Single(b => b.Type == policy.PrimaryType));
        return (policy.CounterReducer().Reduce(selected.Select(b => (b.Type, b.Basis))),
            policy.CounterReducer().Reduce(selected.Select(b => (b.Type, b.Damage))));
    }

    private static double TypedIncomingDamage(Combatant source, Combatant target, double damage,
        RuleEventBus bus, Ew4Random random, int distance)
    {
        var policy = target.Profile.TypeRules!;
        var matched = policy.Types.Where(t => (policy.Counters.Mode != "primary" || policy.IsPrimary(t.Id))
            && bus.HasTypeDamage("combat.modify_incoming_damage", target, source, t.Id, distance)).ToArray();
        if (matched.Length == 0) return damage;
        var types = policy.CounterScope == "all" ? policy.Types.Where(t => policy.Counters.Mode != "primary" || policy.IsPrimary(t.Id)).ToArray() : matched;
        var branches = new List<(string, double)>();
        foreach (var type in types)
        {
            double result = bus.ModifyFiltered("combat.modify_incoming_damage", "damage_multiplier", damage, target, source, random, distance, true, sourceType: type.Id);
            result = bus.ModifyFiltered("combat.modify_incoming_damage", "damage_add", result, target, source, random, distance, true, sourceType: type.Id);
            branches.Add((type.Id, result));
        }
        var effective = policy.CounterScope == "all" ? branches : branches.Where(b => b.Item2 != damage).ToList();
        return effective.Count == 0 ? damage : policy.CounterReducer().Reduce(effective);
    }
}
