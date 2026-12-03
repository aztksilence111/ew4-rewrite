using System.Collections.ObjectModel;
using System.Collections.Concurrent;
using System.Text.Json;
using Ew4.Core;

namespace Ew4.Legacy;

public sealed record EquipmentSetting
{
    public int Id { get; init; } = -1;
    public string? Name { get; init; }
    public string? Description { get; init; }
    public int[] LegacyIds { get; init; } = [];
    public int Price { get; init; }
    public string TargetCategory { get; init; } = "all";
    public bool RequiresFlagSkill { get; init; }
    public bool Consumable { get; init; }
    public int AttackBonus { get; init; }
    public int DefenseBonus { get; init; }
    public int MovementBonus { get; init; }
    public int FieldHealing { get; init; }
    public int AdjacentAttack { get; init; }
    public int AdjacentDefense { get; init; }
    public int AdjacentHealing { get; init; }
    public int EconomicBonusPercent { get; init; }
    public int? RankExperiencePercent { get; init; }
    public int? TitleExperiencePercent { get; init; }
    public int Heal { get; init; }
    public string Morale { get; init; } = "none";
    public bool TrainNextLevel { get; init; }
    public bool Geography { get; init; }
    public bool SeaImmunity { get; init; }
    public bool FullAttackRolls { get; init; }
    public bool FireImmune { get; init; }
    public SkillSlot[] Skills { get; init; } = [];
    public SkillSlot? UseSkill { get; init; }
    public bool ReplaceLegacyEffect { get; init; }

    internal IEnumerable<int> Ids() => new[] { Id }.Concat(LegacyIds);
    internal Dictionary<string, int> Effects()
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        void Add(int effect, int value, bool present = false) { if (value != 0 || present) result.Add(Ew4Commander.Effect(effect), value); }
        Add(0, 0, Geography); Add(1, RankExperiencePercent ?? 0, RankExperiencePercent.HasValue);
        Add(2, TitleExperiencePercent ?? 0, TitleExperiencePercent.HasValue); Add(3, EconomicBonusPercent);
        Add(4, 0, FullAttackRolls); Add(5, FieldHealing); Add(6, 0, Morale == "raise"); Add(7, 0, Morale == "restore");
        Add(8, Heal); Add(9, MovementBonus); Add(10, DefenseBonus); Add(11, AttackBonus); Add(12, 0, SeaImmunity);
        Add(13, AdjacentHealing); Add(14, AdjacentAttack); Add(15, AdjacentDefense); Add(16, 0, FireImmune); Add(17, 0, TrainNextLevel);
        return result;
    }

    internal void Validate()
    {
        if (Id < 0 || LegacyIds == null || LegacyIds.Length > 256 || Ids().Any(i => i < 0) || Ids().Distinct().Count() != 1 + LegacyIds.Length
            || Name?.Length > 256 || Description?.Length > 4096 || string.IsNullOrWhiteSpace(TargetCategory)
            || Morale is not ("none" or "raise" or "restore") || Skills == null || Price < 0
            || new[] { AttackBonus, DefenseBonus, MovementBonus, FieldHealing, AdjacentAttack, AdjacentDefense, AdjacentHealing,
                EconomicBonusPercent, RankExperiencePercent ?? 0, TitleExperiencePercent ?? 0, Heal }.Any(v => v < 0))
            throw new RuleViolation("extension.equipment_settings", "Invalid equipment settings: " + Id);
        var effects = Effects();
        bool consumableEffect(string e) => e is "ew4.item_effect.6" or "ew4.item_effect.7" or "ew4.item_effect.8" or "ew4.item_effect.17";
        if (Consumable ? effects.Count > 1 || effects.Keys.Any(e => !consumableEffect(e)) || Skills.Length > 0
            : effects.Keys.Any(consumableEffect) || UseSkill != null)
            throw new RuleViolation("extension.equipment_settings", "Equipment/consumable effects do not match: " + Id);
    }
}

public sealed class EquipmentSettings
{
    public const string Path = "rewrite/EquipmentSettings.json";
    private static readonly Lazy<Dictionary<int, EquipmentSetting>> defaults = new(() =>
        ExtensionLoader.ParseJson<EquipmentSetting[]>(System.Text.Encoding.UTF8.GetBytes(NumericSettingsDefaults.Equipment))
            .ToDictionary(s => s.Id));
    private readonly Dictionary<int, EquipmentSetting> changed = [];
    // Only compiled defaults enter this bounded cache. Incoming mutable rows
    // are serialized afresh on every comparison, including after caller edits.
    private static readonly ConcurrentDictionary<int, string> defaultSignatures = new();
    public IReadOnlyDictionary<int, EquipmentSetting> Changed => new ReadOnlyDictionary<int, EquipmentSetting>(changed);
    private static string Signature(EquipmentSetting value) => JsonSerializer.Serialize(value with { LegacyIds = value.LegacyIds.Order().ToArray() }, ExtensionLoader.Json);
    private static bool SameAsDefault(EquipmentSetting value) => defaults.Value.ContainsKey(value.Id)
        && Signature(value) == defaultSignatures.GetOrAdd(value.Id, static id => Signature(defaults.Value[id]));
    internal static bool IsDefault(byte[] data)
    {
        var rows = ExtensionLoader.ParseJson<EquipmentSetting[]>(data);
        return rows.Length == defaults.Value.Count && rows.All(r => r != null && r.LegacyIds != null)
            && rows.Select(r => r.Id).Distinct().Count() == rows.Length
            && rows.All(SameAsDefault);
    }
    public EquipmentSettings(EquipmentSetting[] rows)
    {
        if (rows.Length > 2048) throw new RuleViolation("extension.equipment_settings", "Too many equipment rows");
        var ids = new HashSet<int>();
        foreach (var row in rows)
        {
            if (row == null) throw new RuleViolation("extension.equipment_settings", "Null equipment row");
            row.Validate();
            foreach (int id in row.Ids())
                if (!ids.Add(id)) throw new RuleViolation("extension.equipment_settings", "Duplicate equipment ID: " + id);
            if (SameAsDefault(row)) continue;
            foreach (int id in row.Ids()) changed.Add(id, row);
        }
    }
    public EquipmentSetting? Find(int id) => changed.GetValueOrDefault(id);
    public IEnumerable<ExtensionItemBinding> Bindings() => changed.Where(p => p.Value.Skills.Length > 0 || p.Value.UseSkill != null || p.Value.ReplaceLegacyEffect)
        .Select(p => new ExtensionItemBinding("ew4.item." + p.Key, p.Value.Skills.Length > 0 ? p.Value.Skills : null,
            p.Value.UseSkill, p.Value.ReplaceLegacyEffect));

    public Equipment Apply(Equipment item)
    {
        if (!int.TryParse(item.Id.AsSpan(9), out int id) || !changed.TryGetValue(id, out var row)) return item;
        var effects = row.ReplaceLegacyEffect ? new Dictionary<string, int>(StringComparer.Ordinal) : row.Effects();
        string primary = effects.ContainsKey(item.Effect) ? item.Effect : effects.Keys.FirstOrDefault() ?? "";
        int value = effects.GetValueOrDefault(primary);
        effects.Remove(primary);
        return item with { Effect = primary, Value = value, AdditionalEffects = effects.Count == 0 ? null : new ReadOnlyDictionary<string, int>(effects),
            TargetCategory = row.TargetCategory == "all" ? null : row.TargetCategory, RequiresFlagSkill = row.RequiresFlagSkill, Consumable = row.Consumable };
    }
}
