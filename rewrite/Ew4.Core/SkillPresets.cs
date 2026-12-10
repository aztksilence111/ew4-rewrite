using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

// Optional content definitions. Percent fields use 0..100, never 0..1 fractions.
public sealed record SkillPreset
{
    public string Type { get; init; } = "";
    public string? EquipmentItem { get; init; }
    public PresetEquipmentEffects? EquipmentEffects { get; init; }
    public string[]? TargetCategories { get; init; }
    public int? DamageBonusPercent { get; init; }
    public int? CounterattackBonusPercent { get; init; }
    public int? CounterattackPenaltyPercent { get; init; }
    public int? IncomingDamagePercent { get; init; }
    public int? ChancePercent { get; init; }
    public int? TrainingDiscountPercent { get; init; }
    public int? UnitExperienceMultiplier { get; init; }
    public int? DefensePenalty { get; init; }
    public int? TargetPriorityBonus { get; init; }
    public OrderSelector? Source { get; init; }
    public OrderSelector? Recipients { get; init; }
    public string[]? Conditions { get; init; }
    public OrderBonus? Bonus { get; init; }
    public int? PerTurn { get; init; }
    public string? Trigger { get; init; }
}

public sealed record PresetEquipmentEffects
{
    public int MovementBonus { get; init; }
    public int AttackBonus { get; init; }
    public int DefenseBonus { get; init; }
    public int FieldHealing { get; init; }
    public int AdjacentAttack { get; init; }
    public int AdjacentDefense { get; init; }
    public int AdjacentHealing { get; init; }
    public bool FullAttackRolls { get; init; }
    public string? TargetCategory { get; init; }
}

public static class SkillPresets
{
    public static IEnumerable<SkillPreset> Components(ExtensionSkill skill) =>
        (skill.Preset == null ? Enumerable.Empty<SkillPreset>() : new[] { skill.Preset }).Concat(skill.Presets);
    public static void Validate(ExtensionSkill skill, int apiVersion)
    {
        if (skill.Presets == null || skill.Presets.Count > 16 || skill.Presets.Any(p => p == null)
            || skill.Preset != null && skill.Presets.Count > 0)
            throw new RuleViolation("preset.configuration", "Choose preset or up to 16 presets");
        if (skill.Presets.Count > 0)
        {
            if (apiVersion < 3 || skill.Kind != "passive" || skill.Effects.Count != 0 || skill.Order != null
                || skill.Maneuver != null || skill.TerritoryAura != null || skill.RecoveryNetwork != null)
                throw new RuleViolation("preset.configuration", "Preset composition requires an API 3 passive skill");
            foreach (var component in skill.Presets)
                Validate(skill with { Preset = component, Presets = Array.Empty<SkillPreset>(), NativeEffects = Array.Empty<NativeSkillEffect>(), NativeSkills = Array.Empty<string>() }, apiVersion);
            return;
        }
        if (skill.Preset is not { } p) return;
        if (TacticalSkillPresets.IsType(p.Type))
        {
            TacticalSkillPresets.Validate(skill, p, apiVersion);
            return;
        }
        if (apiVersion < 3 || skill.Kind != "passive" || skill.Effects.Count != 0 || skill.NativeEffects.Count != 0
            || skill.NativeSkills.Length != 0 || skill.Maneuver != null || skill.TerritoryAura != null
            || skill.RecoveryNetwork != null || skill.Order != null)
            throw new RuleViolation("preset.configuration", "Presets require a separate API 3 passive skill: " + skill.Id);
        string allowed = p.Type switch {
            "equipment" => "equipmentItem equipmentEffects",
            "hydrology" => "",
            "instructor" => "trainingDiscountPercent unitExperienceMultiplier",
            "anti_unit" => "targetCategories damageBonusPercent",
            "crossfire" => "counterattackBonusPercent",
            "artillery_close" => "damageBonusPercent",
            "tactical_mastery" or "surprise" => "chancePercent",
            "arrogant" => "incomingDamagePercent targetPriorityBonus",
            "reckless" => "damageBonusPercent counterattackPenaltyPercent",
            "aged" => "defensePenalty",
            "careless" => "chancePercent incomingDamagePercent",
            _ => throw new RuleViolation("preset.type", "Unknown preset type: " + p.Type) };
        var supplied = new Dictionary<string, object?> {
            ["equipmentItem"] = p.EquipmentItem, ["equipmentEffects"] = p.EquipmentEffects,
            ["targetCategories"] = p.TargetCategories, ["damageBonusPercent"] = p.DamageBonusPercent,
            ["counterattackBonusPercent"] = p.CounterattackBonusPercent, ["counterattackPenaltyPercent"] = p.CounterattackPenaltyPercent,
            ["incomingDamagePercent"] = p.IncomingDamagePercent, ["chancePercent"] = p.ChancePercent,
            ["trainingDiscountPercent"] = p.TrainingDiscountPercent, ["unitExperienceMultiplier"] = p.UnitExperienceMultiplier,
            ["defensePenalty"] = p.DefensePenalty, ["targetPriorityBonus"] = p.TargetPriorityBonus,
            ["source"] = p.Source, ["recipients"] = p.Recipients, ["conditions"] = p.Conditions,
            ["bonus"] = p.Bonus, ["perTurn"] = p.PerTurn, ["trigger"] = p.Trigger };
        if (supplied.Any(kv => kv.Value != null && !allowed.Split(' ').Contains(kv.Key))
            || new[] { p.DamageBonusPercent, p.CounterattackBonusPercent, p.CounterattackPenaltyPercent,
                p.IncomingDamagePercent, p.ChancePercent, p.TrainingDiscountPercent }.Any(v => v is < 0 or > 100)
            || p.UnitExperienceMultiplier is < 1 or > 10 || p.DefensePenalty is < 0 or > 1000
            || p.TargetPriorityBonus is < 0 or > 10000)
            throw new RuleViolation("preset.parameters", "Invalid parameters for preset " + p.Type);
        if (p.Type == "anti_unit" && (p.TargetCategories == null || p.TargetCategories.Length is < 1 or > 64
            || p.TargetCategories.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 128) || p.TargetCategories.Distinct().Count() != p.TargetCategories.Length))
            throw new RuleViolation("preset.categories", "anti_unit requires unique targetCategories");
        if (p.Type == "equipment")
        {
            if ((p.EquipmentItem == null) == (p.EquipmentEffects == null)
                || p.EquipmentItem != null && (!p.EquipmentItem.StartsWith("ew4.item.", StringComparison.Ordinal)
                    || !int.TryParse(p.EquipmentItem.AsSpan(9), out int id) || id < 0 || p.EquipmentItem != "ew4.item." + id))
                throw new RuleViolation("preset.equipment", "Choose equipmentItem or equipmentEffects");
            if (p.EquipmentEffects is { } e && (new[] { e.MovementBonus, e.AttackBonus, e.DefenseBonus, e.FieldHealing,
                e.AdjacentAttack, e.AdjacentDefense, e.AdjacentHealing }.Any(v => v is < 0 or > 1000)
                || e.TargetCategory != null && string.IsNullOrWhiteSpace(e.TargetCategory)))
                throw new RuleViolation("preset.equipment", "Equipment effect values must be 0..1000");
        }
    }

    public static string Name(SkillPreset p) => p.Type switch {
        "equipment" => "装备效果", "hydrology" => "水文学", "instructor" => "教官", "anti_unit" => "兵种克制",
        "crossfire" => "交叉火力", "artillery_close" => "炮兵冲锋", "tactical_mastery" => "战术精通",
        "surprise" => "出其不意", "arrogant" => "傲慢", "reckless" => "鲁莽", "aged" => "衰老", "careless" => "疏忽大意", _ => TacticalSkillPresets.Name(p) };
    public static string Description(SkillPreset p) => p.Type switch {
        "equipment" when p.EquipmentEffects is { } e => (e.TargetCategory is not (null or "all") ? $"适用于{CategoryName(e.TargetCategory)}。" : "") + string.Join("；", new[] {
            e.MovementBonus > 0 ? $"移动力+{e.MovementBonus}" : null, e.AttackBonus > 0 ? $"攻击加值+{e.AttackBonus}" : null,
            e.DefenseBonus > 0 ? $"防御加值+{e.DefenseBonus}" : null, e.FieldHealing > 0 ? $"回合结束野外补给+{e.FieldHealing}" : null,
            e.AdjacentAttack > 0 ? $"相邻友军攻击加值+{e.AdjacentAttack}" : null,
            e.AdjacentDefense > 0 ? $"相邻友军防御加值+{e.AdjacentDefense}" : null,
            e.AdjacentHealing > 0 ? $"相邻友军回合结束恢复+{e.AdjacentHealing}" : null,
            e.FullAttackRolls ? "全兵种按满血档位结算攻击次数" : null }.OfType<string>()),
        "hydrology" => "渡河按普通地形代价消耗移动力。",
        "instructor" => $"训练资源消耗减少{p.TrainingDiscountPercent ?? 10}%，战斗获得的部队经验变为{p.UnitExperienceMultiplier ?? 2}倍。",
        "anti_unit" => $"对{string.Join("、", (p.TargetCategories ?? []).Select(CategoryName))}伤害增加{p.DamageBonusPercent ?? 10}%。",
        "crossfire" => $"反击伤害增加{p.CounterattackBonusPercent ?? 10}%。",
        "artillery_close" => $"炮兵在一格距离作战时伤害增加{p.DamageBonusPercent ?? 10}%。",
        "tactical_mastery" => $"主动攻击结束后有{p.ChancePercent ?? 10}%概率获得一次额外攻击，每个本方回合最多一次；骑兵歼灭续击优先。",
        "surprise" => $"主动攻击有{p.ChancePercent ?? 10}%概率使敌方无法反击。",
        "arrogant" => $"受到伤害增加{p.IncomingDamagePercent ?? 5}%，敌方攻击目标评分增加{p.TargetPriorityBonus ?? 10}点。",
        "reckless" => $"主动攻击伤害增加{p.DamageBonusPercent ?? 10}%，反击伤害减少{p.CounterattackPenaltyPercent ?? 10}%。",
        "aged" => $"防御加值与护甲合计减少{p.DefensePenalty ?? 1}，最低为0。",
        "careless" => $"受到攻击时有{p.ChancePercent ?? 5}%概率使本次伤害增加{p.IncomingDamagePercent ?? 100}%。", _ => TacticalSkillPresets.Description(p) };
    private static string CategoryName(string category) => category switch {
        "infantry" => "步兵", "cavalry" => "骑兵", "artillery" => "炮兵", "naval" => "舰艇", "fort" => "要塞", _ => category };

    private static IEnumerable<SkillPreset> Bound(Combatant unit, RuleEventBus? bus) => bus?.PresetsEnabled == true
        ? bus.Bound(unit).Where(p => p.Skill.Kind == "passive").SelectMany(p => Components(p.Skill)) : Enumerable.Empty<SkillPreset>();
    private static IEnumerable<PresetEquipmentEffects> Equipment(Combatant unit, RuleEventBus? bus) => Bound(unit, bus)
        .Where(p => p.Type == "equipment" && p.EquipmentEffects != null).Select(p => p.EquipmentEffects!)
        .Where(e => e.TargetCategory is null or "all" || UnitTypes.Effect(unit.Profile, e.TargetCategory));
    public static int Movement(Combatant u, RuleEventBus? bus) => Equipment(u, bus).Sum(e => e.MovementBonus);
    public static int FieldHealing(Combatant u, RuleEventBus? bus) => Equipment(u, bus).Sum(e => e.FieldHealing);
    public static bool FullStrength(Combatant u, RuleEventBus? bus) => Equipment(u, bus).Any(e => e.FullAttackRolls);
    public static bool IgnoreRivers(Combatant u, RuleEventBus? bus) => Bound(u, bus).Any(p => p.Type == "hydrology");
    public static Combatant OwnCombat(Combatant u, RuleEventBus? bus)
    {
        if (bus?.PresetsEnabled != true) return u;
        int attack = Equipment(u, bus).Sum(e => e.AttackBonus), defense = Equipment(u, bus).Sum(e => e.DefenseBonus);
        var penalties = Bound(u, bus).Where(p => p.Type == "aged").ToArray();
        int adjusted = checked(u.DefenseBonus + defense);
        int armor = u.Armor;
        if (penalties.Length > 0)
        {
            int total = Math.Max(0, checked(adjusted + armor - penalties.Sum(p => p.DefensePenalty ?? 1)));
            adjusted = Math.Min(Math.Max(0, adjusted), total); armor = total - adjusted;
        }
        return u with { AttackBonus = checked(u.AttackBonus + attack), DefenseBonus = adjusted, Armor = armor };
    }
    public static Combatant Context(WorldState w, UnitState u, Combatant value, RuleEventBus? bus)
    {
        if (bus?.PresetAurasEnabled != true || WorldUnitLayers.Air(w, u)) return value;
        var map = new HexMap(w.Width, w.Height);
        var nearby = PlanningScope.Queries(w)?.Nearby(map, u.Cell, 1, false) ?? w.Units;
        var effects = nearby.Where(s => s.Id != u.Id && !WorldUnitLayers.Air(w, s) && w.Cells[s.Cell].Terrain.Active
            && WorldDiplomacy.Allied(w, u.Owner, s.Owner) && map.Distance(s.Cell, u.Cell) == 1)
            .SelectMany(s => Equipment(s.Combatant, bus)).ToArray();
        return value with { AttackBonus = checked(value.AttackBonus + effects.Sum(e => e.AdjacentAttack)),
            DefenseBonus = checked(value.DefenseBonus + effects.Sum(e => e.AdjacentDefense)) };
    }
    public static int AdjacentHealing(WorldState w, UnitState u, RuleEventBus? bus)
    {
        if (bus?.PresetAurasEnabled != true || WorldUnitLayers.Air(w, u)) return 0;
        var map = new HexMap(w.Width, w.Height);
        return w.Units.Where(s => s.Id != u.Id && !WorldUnitLayers.Air(w, s) && w.Cells[s.Cell].Terrain.Active
            && WorldDiplomacy.Allied(w, u.Owner, s.Owner) && map.Distance(s.Cell, u.Cell) == 1)
            .Sum(s => Equipment(s.Combatant, bus).Sum(e => e.AdjacentHealing));
    }
    internal static IReadOnlyDictionary<string, int> HealingAuras(WorldState w, RuleEventBus bus)
    {
        // Select from the same pre-settlement world as original equipment
        // healers. Sequential HP/burning settlement cannot change later targets.
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!bus.PresetAurasEnabled) return result;
        var map = new HexMap(w.Width, w.Height);
        var units = w.Units.Where(u => !WorldUnitLayers.Air(w, u)).ToLookup(u => u.Cell);
        foreach (var source in w.Units.Where(u => !WorldUnitLayers.Air(w, u) && w.Cells[u.Cell].Terrain.Active))
        {
            int amount = Equipment(source.Combatant, bus).Sum(e => e.AdjacentHealing);
            if (amount == 0) continue;
            foreach (var target in map.Within(source.Cell, 1, false).SelectMany(cell => units[cell])
                .Where(u => WorldDiplomacy.Allied(w, source.Owner, u.Owner)))
                result[target.Id] = checked((result.TryGetValue(target.Id, out int previous) ? previous : 0) + amount);
        }
        return result;
    }
    private static bool Roll(Ew4Random rng, int chance) => chance > 0 && (chance == 100 || rng.Next(100) < chance);
    public static bool SuppressCounter(Combatant u, RuleEventBus? bus, Ew4Random rng) =>
        Bound(u, bus).Where(p => p.Type == "surprise").Any(p => Roll(rng, p.ChancePercent ?? 10));
    public static double Damage(Combatant source, Combatant target, double damage, bool counter, int distance,
        RuleEventBus? bus, Ew4Random rng)
    {
        foreach (var p in Bound(source, bus))
            damage *= p.Type switch {
                "anti_unit" when UnitTypes.Any(target.Profile, p.TargetCategories!) => 1 + (p.DamageBonusPercent ?? 10) / 100d,
                "crossfire" when counter => 1 + (p.CounterattackBonusPercent ?? 10) / 100d,
                "artillery_close" when distance == 1 && UnitTypes.Effect(source.Profile, "artillery") => 1 + (p.DamageBonusPercent ?? 10) / 100d,
                "reckless" => counter ? 1 - (p.CounterattackPenaltyPercent ?? 10) / 100d : 1 + (p.DamageBonusPercent ?? 10) / 100d,
                _ => 1 };
        foreach (var p in Bound(target, bus))
        {
            if (p.Type == "arrogant") damage *= 1 + (p.IncomingDamagePercent ?? 5) / 100d;
            if (p.Type == "careless" && Roll(rng, p.ChancePercent ?? 5)) damage *= 1 + (p.IncomingDamagePercent ?? 100) / 100d;
        }
        return damage;
    }
    public static Resources TrainingCost(Combatant u, Resources cost, RuleEventBus? bus)
    {
        int discount = Bound(u, bus).Where(p => p.Type == "instructor").Select(p => p.TrainingDiscountPercent ?? 10).DefaultIfEmpty(0).Max();
        long Part(long n) => checked(n / 100 * (100 - discount) + n % 100 * (100 - discount) / 100);
        return new(Part(cost.Money), Part(cost.Industry), Part(cost.Food));
    }
    public static long Experience(Combatant u, long amount, RuleEventBus? bus) => checked(amount * Bound(u, bus)
        .Where(p => p.Type == "instructor").Select(p => p.UnitExperienceMultiplier ?? 2).DefaultIfEmpty(1).Max());
    public static long TargetScore(Combatant target, long score, RuleEventBus? bus) => checked(score + Bound(target, bus)
        .Where(p => p.Type == "arrogant").Sum(p => p.TargetPriorityBonus ?? 10));
    public static WorldState AfterAttack(WorldState after, string id, bool cavalryRetained,
        RuleEventBus? bus, List<WorldNotice> notices)
    {
        if (bus?.PresetsEnabled != true || cavalryRetained || after.Units.SingleOrDefault(u => u.Id == id) is not { } u
            || after.Outcome != BattleOutcome.Continue) return after;
        int chance = Bound(u.Combatant, bus).Where(p => p.Type == "tactical_mastery")
            .Select(p => p.ChancePercent ?? 10).DefaultIfEmpty(0).Max();
        var faction = after.Factions.Single(f => f.Id == u.Owner);
        string key = "preset.extra_attack." + id;
        if (faction.TurnUses.ContainsKey(key) || chance == 0) return after;
        var rng = new Ew4Random(after.RandomState);
        bool success = Roll(rng, chance);
        after = after with { RandomState = rng.State };
        if (!success) return after;
        var uses = faction.TurnUses.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal); uses[key] = 1;
        notices.Add(new("preset.extra_attack", id));
        return after with { Factions = after.Factions.Select(f => f.Id == faction.Id ? f with { TurnUses = uses } : f).ToArray(),
            Units = after.Units.Select(unit => unit.Id == id ? unit with { Acted = false, RemainingMovement = 0 } : unit).ToArray() };
    }
}
