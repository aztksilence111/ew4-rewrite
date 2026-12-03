using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Ew4.Core;

// A native effect retains its original trigger, category restrictions and rounding.
public sealed record NativeSkillEffect
{
    public string Type { get; init; } = "";
    public IReadOnlyDictionary<string, double> Parameters { get; init; } = new Dictionary<string, double>();
}

public static class NativeSkillComposition
{
    public static SkillSlot Bind(SkillSlot slot, IReadOnlyDictionary<string, ExtensionSkill> skills)
    {
        if (slot.NativeEffects != null || !skills.TryGetValue(slot.Id, out var skill) || skill.NativeEffects.Count == 0) return slot;
        return slot with { NativeEffects = Freeze(skill.NativeEffects) };
    }
    public static bool IsType(string? id) => id != null && id.StartsWith("ew4.skill.", StringComparison.Ordinal)
        && int.TryParse(id.Substring(10), out int number) && number >= 0 && number < 40 && Ew4Combat.Skill(number) == id;

    public static void Validate(IReadOnlyList<NativeSkillEffect>? effects)
    {
        if (effects == null || effects.Count > 40 || effects.Any(e => e == null || !IsType(e.Type) || e.Parameters == null)
            || effects.Select(e => e.Type).Distinct(StringComparer.Ordinal).Count() != effects.Count)
            throw new RuleViolation("extension.native_effects", "Invalid or duplicate native effect type");
        foreach (var effect in effects)
        {
            if (!LegacySkillParameters.Default.Skills.ContainsKey(effect.Type))
            {
                if (effect.Parameters.Count != 0) throw new RuleViolation("extension.native_effects", "Boolean native effect has no numeric parameters: " + effect.Type);
            }
            else LegacySkillParameters.ValidateValues(effect.Type, effect.Parameters);
        }
    }

    public static IReadOnlyList<NativeSkillEffect> Freeze(IReadOnlyList<NativeSkillEffect> effects) => Array.AsReadOnly(effects.Select(e => e with {
        Parameters = new ReadOnlyDictionary<string, double>(e.Parameters.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)) }).ToArray());

    public static IReadOnlyList<SkillSlot> FreezeSlots(IEnumerable<SkillSlot> slots) => Array.AsReadOnly(slots.Select(s =>
        s.NativeEffects == null ? s : s with { NativeEffects = Freeze(s.NativeEffects) }).ToArray());

    public static IEnumerable<SkillSlot> Slots(Combatant unit) => unit.Profile.SkillSlots.Concat(unit.SkillSlots);
    public static bool Has(IEnumerable<SkillSlot> slots, string type) => slots.Any(s => s.NativeEffects?.Any(e => e.Type == type) == true);

    // Same-type effects select the strongest value for each parameter.
    // Cost percentages and incoming naval multipliers select the smallest value.
    public static double Value(IEnumerable<SkillSlot> slots, bool native, string type, string key, double fallback)
    {
        double? selected = native ? fallback : null;
        bool minimum = type == Ew4Combat.Skill(16) || key == "percent" && type != Ew4Combat.Skill(31) && type != Ew4Combat.Skill(32);
        foreach (var effect in slots.Where(s => s.NativeEffects != null).SelectMany(s => s.NativeEffects!).Where(e => e.Type == type))
        {
            double value = effect.Parameters.TryGetValue(key, out double configured) ? configured : fallback;
            selected = !selected.HasValue ? value : minimum ? Math.Min(selected.Value, value) : Math.Max(selected.Value, value);
        }
        return selected ?? fallback;
    }

    public static double Value(Combatant unit, int id, string key, double fallback) => Value(Slots(unit),
        !unit.Profile.LegacySkillOverrides.Contains(Ew4Combat.Skill(id)) && (unit.Skills.Contains(Ew4Combat.Skill(id))
            || unit.Profile.SkillSlots.Any(s => s.Id == Ew4Combat.Skill(id))), Ew4Combat.Skill(id), key, fallback);
    public static double Value(Commander commander, int id, string key, double fallback) => Value(commander.SkillSlots,
        !commander.LegacySkillOverrides.Contains(Ew4Combat.Skill(id)) && commander.Skills.Contains(Ew4Combat.Skill(id)), Ew4Combat.Skill(id), key, fallback);

    public static int CostPercent(Combatant unit, string type, int fallback) => IsType(type)
        ? checked((int)Value(Slots(unit), !unit.Profile.LegacySkillOverrides.Contains(type)
            && (unit.Skills.Contains(type) || unit.Profile.SkillSlots.Any(s => s.Id == type)), type, "percent", fallback)) : fallback;
}
