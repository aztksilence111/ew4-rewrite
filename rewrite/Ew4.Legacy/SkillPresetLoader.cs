using Ew4.Core;

namespace Ew4.Legacy;

public sealed partial class ExtensionLoader
{
    private static ExtensionSkill ResolvePreset(ExtensionSkill skill, Func<string, Equipment> equipment)
    {
        if (skill.Presets.Count > 0)
        {
            var parts = skill.Presets.Select(p => ResolvePreset(new ExtensionSkill {
                Id = skill.Id, Preset = p, DescriptionKey = skill.DescriptionKey
            }, equipment)).ToArray();
            return TacticalSkillPresets.Compile(skill with {
                Presets = parts.Select(s => s.Preset!).ToArray(),
                NameKey = skill.NameKey.Length > 0 ? skill.NameKey : string.Join("·", parts.Select(s => s.NameKey)),
                DescriptionKey = skill.DescriptionKey.Length > 0 ? skill.DescriptionKey : string.Join("", parts.Select(s => s.DescriptionKey))
            });
        }
        if (skill.Preset is not { } preset) return skill;
        if (preset.EquipmentItem is { } id)
        {
            var item = equipment(id);
            int[] supported = [4, 5, 9, 10, 11, 13, 14, 15];
            var effectNames = new[] { item.Effect }.Concat(item.AdditionalEffects?.Keys ?? Enumerable.Empty<string>())
                .Where(s => s.Length > 0).ToArray();
            if (item.Consumable || effectNames.Length == 0 || effectNames.Any(s => !supported.Any(n => Ew4Commander.Effect(n) == s)))
                throw new RuleViolation("preset.equipment", "Referenced item must contain only movement, attack, defense, healing, aura or full-strength effects: " + id);
            preset = preset with { EquipmentItem = null, EquipmentEffects = new() {
                MovementBonus = item.EffectValue(Ew4Commander.Effect(9)), AttackBonus = item.EffectValue(Ew4Commander.Effect(11)),
                DefenseBonus = item.EffectValue(Ew4Commander.Effect(10)), FieldHealing = item.EffectValue(Ew4Commander.Effect(5)),
                AdjacentAttack = item.EffectValue(Ew4Commander.Effect(14)), AdjacentDefense = item.EffectValue(Ew4Commander.Effect(15)),
                AdjacentHealing = item.EffectValue(Ew4Commander.Effect(13)), FullAttackRolls = item.HasEffect(Ew4Commander.Effect(4)),
                TargetCategory = item.TargetCategory } };
        }
        skill = skill with { Preset = preset, NameKey = skill.NameKey.Length > 0 ? skill.NameKey : SkillPresets.Name(preset),
            DescriptionKey = skill.DescriptionKey.Length > 0 ? skill.DescriptionKey : SkillPresets.Description(preset) };
        SkillPresets.Validate(skill, 3);
        return TacticalSkillPresets.Compile(skill);
    }
}
