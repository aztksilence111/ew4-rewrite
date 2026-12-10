using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

// Compiled once into the existing order engine; no character IDs or Mod balance here.
public static class TacticalSkillPresets
{
    public static bool IsType(string type) => type is "movement_support" or "combat_support" or "recovery_support"
        or "morale_support" or "range_support" or "full_strength" or "extra_action" or "kill_continuation"
        or "battle_recovery" or "battle_morale";

    public static CommandOrder Rule(SkillPreset p)
    {
        bool battle = p.Type is "battle_recovery" or "battle_morale";
        string ev = p.Type is "movement_support" or "recovery_support" or "morale_support" ? "start"
            : battle ? p.Trigger == "after_defend" ? "after_defend" : "after_attack" : "combat";
        var conditions = p.Conditions ?? Array.Empty<string>();
        if (battle && (p.Trigger ?? "kill") == "kill") conditions = conditions.Append("kill").ToArray();
        OrderSelector Deployed(OrderSelector selector) => selector with { Conditions = selector.Conditions.Append("deployed").Distinct().ToArray() };
        return new() {
            Event = ev, Source = Deployed(p.Source ?? new()),
            Recipients = Deployed(p.Recipients ?? new() { Radius = 0, Count = 32, Conditions = ["self"] }),
            Bonus = p.Bonus ?? (p.Type == "full_strength" ? new() { FullStrength = true } : new()),
            Conditions = conditions, Uses = p.PerTurn ?? (battle ? 1 : 0),
            Plan = p.Type is "extra_action" or "kill_continuation" ? "preset_" + p.Type : battle ? "preset_battle" : null,
            Followup = p.Type is "extra_action" or "kill_continuation" ? p.PerTurn ?? 1 : 0,
        };
    }

    public static void Validate(ExtensionSkill skill, SkillPreset p, int api)
    {
        if (api < 3 || skill.Kind != "passive" || skill.Order != null || skill.Effects.Count != 0
            || skill.Maneuver != null || skill.TerritoryAura != null || skill.RecoveryNetwork != null
            || p.EquipmentItem != null || p.EquipmentEffects != null || p.TargetCategories != null
            || p.DamageBonusPercent != null || p.CounterattackBonusPercent != null || p.CounterattackPenaltyPercent != null
            || p.IncomingDamagePercent != null || p.ChancePercent != null || p.TrainingDiscountPercent != null
            || p.UnitExperienceMultiplier != null || p.DefensePenalty != null || p.TargetPriorityBonus != null
            || p.PerTurn is < 1 or > 6 || p.Trigger != null && (p.Type is not ("battle_recovery" or "battle_morale")
                || p.Trigger is not ("kill" or "after_attack" or "after_defend")))
            throw new RuleViolation("preset.parameters", "Invalid tactical preset: " + p.Type);
        if (p.Source?.Conditions == null && p.Source != null || p.Recipients?.Conditions == null && p.Recipients != null)
            throw new RuleViolation("preset.parameters", "Null selector conditions");
        var rule = Rule(p);
        var b = rule.Bonus;
        // Reject irrelevant bonuses, so a typo never silently changes a different mechanic.
        var allowed = p.Type switch {
            "movement_support" => new OrderBonus { Movement = b.Movement, Waivers = b.Waivers },
            "combat_support" => new OrderBonus { Attack = b.Attack, Defense = b.Defense, CounterAttack = b.CounterAttack,
                CounterDefense = b.CounterDefense, SuppressCounter = b.SuppressCounter, IgnoreEvasion = b.IgnoreEvasion,
                IgnoreTerrain = b.IgnoreTerrain, IgnoreBuilding = b.IgnoreBuilding, LowerAttack = b.LowerAttack, UpperAttack = b.UpperAttack },
            "range_support" => new OrderBonus { Range = b.Range },
            "full_strength" => new OrderBonus { FullStrength = true },
            "recovery_support" or "battle_recovery" => new OrderBonus { Heal = b.Heal, HealFraction = b.HealFraction },
            "morale_support" or "battle_morale" => new OrderBonus { Morale = b.Morale, MoraleChange = b.MoraleChange, MoraleFloor = b.MoraleFloor },
            _ => new OrderBonus(),
        };
        bool EqualBonus(OrderBonus x, OrderBonus y) => (x with { Waivers = Array.Empty<string>() }) == (y with { Waivers = Array.Empty<string>() })
            && x.Waivers != null && y.Waivers != null && x.Waivers.SequenceEqual(y.Waivers);
        if (!EqualBonus(b, allowed) || p.Type is "range_support" or "full_strength" or "movement_support"
                && rule.Conditions.Length != 0
            || p.Type is not ("extra_action" or "kill_continuation" or "battle_recovery" or "battle_morale") && p.PerTurn != null)
            throw new RuleViolation("preset.parameters", "Unsupported bonus or timing for " + p.Type);
        CommandOrders.Validate(new() { Id = skill.Id, Kind = "passive", Order = rule }, api);
    }

    public static ExtensionSkill Compile(ExtensionSkill skill)
    {
        var rules = SkillPresets.Components(skill).Where(p => IsType(p.Type)).Select(Rule).ToArray();
        return rules.Length == 0 ? skill : skill with {
            Order = rules[0] with { Additional = rules.Skip(1).ToArray() }
        };
    }

    public static string Name(SkillPreset p) => p.Type switch {
        "movement_support" => "机动支援", "combat_support" => "作战协同", "recovery_support" => "回合恢复",
        "morale_support" => "士气鼓舞", "range_support" => "射程支援", "full_strength" => "战力维持",
        "extra_action" => "完整再动", "kill_continuation" => "歼敌续攻", "battle_recovery" => "战果恢复",
        "battle_morale" => "战果鼓舞", _ => p.Type };

    public static string Description(SkillPreset p)
    {
        var r = Rule(p); var b = r.Bonus;
        string Cat(string s) => s switch {
            "infantry" => "步兵", "cavalry" => "骑兵", "artillery" => "机动炮兵", "naval" => "舰艇", "fort" => "固定火力", "air" => "航空部队",
            _ => throw new RuleViolation("preset.description", "Custom categories require descriptionKey") };
        string Site(string s) => s switch {
            "land" => "平地", "sea" => "海面", "plant" => "植被地", "forest" => "林地", "desert" => "沙漠", "hill" => "丘陵", "mountain" => "山地", "road" => "道路",
            "city" => "城市", "farmland" => "农田", "port" => "港口", "airport" => "机场", "factory" => "工厂", "stable" => "马厩",
            _ => throw new RuleViolation("preset.description", "Custom sites require descriptionKey") };
        string Condition(string c) => c switch {
            "self" or "deployed" => "", "mobile" => "地面机动部队", "ground" => "地面部队", "high_morale" => "士气高昂",
            "normal_morale" => "士气至少正常", "low_morale" => "士气低于正常", "no_commander" => "无将领",
            "own" => "位于本国地块", "city" => "驻本国城市", "settled" => "连续驻留", "fortified" => "位于已建工事",
            "stationary" => "本回合未移动", "last_stationary" => "上回合未移动", "damaged" => "生命受损",
            "fresh" => "尚未行动", "not_attacked" => "尚未主攻", "spent" => "已经行动", "no_building" => "位于无建筑地块",
            "infantry_near" => "相邻有其他本国步兵", "artillery_near" => "相邻有其他本国炮兵", "two_categories_near" => "2格内有至少2种其他本国地面战斗兵种",
            "port_two" => "在本国港口2格内", "city_near" => "在本国城市1格内", "city_two" => "在本国城市2格内",
            "no_artillery_two" => "2格内无其他本国炮兵", "main" => "普通主攻时", "counter" => "普通反击时",
            "enemy_siege" => "目标为城市驻军或固定火力", "enemy_infantry" => "目标为步兵", "enemy_naval" => "目标为舰艇",
            "enemy_fort" => "目标为固定火力", "enemy_ground" => "目标为地面部队", "adjacent" => "交战距离1格", "distant" => "交战距离至少2格",
            _ => throw new RuleViolation("preset.description", "This condition requires an explicit descriptionKey: " + c) };
        string Constraints(OrderSelector selector)
        {
            if (selector.Abilities.Length > 0) throw new RuleViolation("preset.description", "Ability selectors require descriptionKey");
            return string.Join("、", selector.Conditions.Select(Condition).Where(s => s.Length > 0)
                .Concat(selector.Categories.Length > 0 ? new[] { "兵种为" + string.Join("或", selector.Categories.Select(Cat)) } : Array.Empty<string>())
                .Concat(selector.Terrains.Length > 0 ? new[] { "位于" + string.Join("或", selector.Terrains.Select(Site)) } : Array.Empty<string>())
                .Concat(selector.Buildings.Length > 0 ? new[] { "驻" + string.Join("或", selector.Buildings.Select(Site)) } : Array.Empty<string>())
                .Concat(selector.MinHealth > 0 ? new[] { $"生命至少{selector.MinHealth * 100:0.##}%" } : Array.Empty<string>())
                .Concat(selector.MaxHealth < 1 ? new[] { $"生命至多{selector.MaxHealth * 100:0.##}%" } : Array.Empty<string>()));
        }
        string effect = p.Type switch {
            "extra_action" => $"每个所属方回合额外完整行动{r.Followup}次",
            "kill_continuation" => $"主攻击毁目标后恢复攻击并保留战前剩余移动，每个所属方回合至多{r.Followup}次",
            "movement_support" => $"移动预算增加{b.Movement}" + (b.Waivers.Length > 0 ? "，免除" + string.Join("、", b.Waivers.Select(s => s == "river" ? "无桥河道" : Site(s))) + "的额外移动消耗" : ""),
            "range_support" => $"最大射程+{b.Range}",
            "full_strength" => "按满血档位结算攻击次数",
            "recovery_support" or "battle_recovery" => $"恢复{b.Heal}点或最大生命{b.HealFraction * 100:0.##}%，取较大值",
            "morale_support" or "battle_morale" => (b.MoraleChange != 0 ? $"士气变化{b.MoraleChange:+0;-0;0}级" : "调整士气") + (b.Morale is int m ? $"，设为{m}" : "")
                + (b.MoraleFloor is int f ? $"，最低恢复至{f}" : ""),
            _ => string.Join("，", new[] {
                b.Attack > 0 ? $"主攻伤害+{b.Attack * 100:0.##}%" : null, b.Defense > 0 ? $"受到敌军主攻的伤害减少{b.Defense * 100:0.##}%" : null,
                b.CounterAttack > 0 ? $"反击伤害+{b.CounterAttack * 100:0.##}%" : null, b.CounterDefense > 0 ? $"所受反击伤害减少{b.CounterDefense * 100:0.##}%" : null,
                b.SuppressCounter ? "普通主攻取消目标本次反击" : null, b.IgnoreEvasion ? "无视回避" : null,
                b.IgnoreTerrain > 0 ? $"忽略目标地形防御的{b.IgnoreTerrain * 100:0.##}%" : null,
                b.IgnoreBuilding > 0 ? $"忽略目标建筑防御的{b.IgnoreBuilding * 100:0.##}%" : null,
                b.LowerAttack > 0 ? $"基础攻击下限+{b.LowerAttack}" : null, b.UpperAttack > 0 ? $"基础攻击上限+{b.UpperAttack}" : null }.OfType<string>())
        };
        bool sampled = r.Event != "combat";
        string source = Constraints(r.Source);
        string target = r.Recipients.Conditions.Contains("self") ? "本部" : $"{r.Recipients.Radius}格内"
            + (sampled ? $"按{r.Recipients.Sort switch { "health" => "生命比例", "morale" => "士气", "training" => "训练阶段", _ => "距离" }}从低到高选取最多{r.Recipients.Count}支" : "全部")
            + (r.Recipients.Other ? "其他" : "") + (r.Recipients.Allied ? "本国或外交盟国" : r.Recipients.Own ? "本国" : "敌方") + "部队";
        string recipient = Constraints(r.Recipients);
        string timing = p.Type is "battle_recovery" or "battle_morale" ? (p.Trigger ?? "kill") switch {
            "kill" => "主攻击毁目标后，", "after_defend" => "防守存活后，", _ => "主攻结束后，" }
            : r.Event == "start" ? "来源所属方回合开始，" : p.Type == "extra_action" ? "普通主攻结束后，" : "";
        string combat = string.Join("、", (p.Conditions ?? Array.Empty<string>()).Select(Condition));
        return (source.Length > 0 ? "来源" + source + "时，" : "") + timing + target + (recipient.Length > 0 ? "（" + recipient + "）" : "")
            + (combat.Length > 0 ? "，" + combat : "") + "：" + effect
            + (p.Type is "battle_recovery" or "battle_morale" ? $"；每个来源所属方回合区间至多{r.Uses}次" : "") + "。";
    }
}
