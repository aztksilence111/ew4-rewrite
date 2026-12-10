using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public sealed class RuleViolation : Exception
{
    public string Code { get; }
    public RuleViolation(string code, string detail) : base(detail) => Code = code;
}

public sealed class Ew4Random
{
    public ulong State { get; private set; }
    public Ew4Random(ulong seed) => State = seed;
    internal void Commit(ulong state) => State = state;
    public int Next(int bound)
    {
        if (bound < 0) throw new ArgumentOutOfRangeException(nameof(bound));
        if (bound == 0) return 0;
        State = unchecked(State * 214013UL + 2531011UL);
        return (int)(((State >> 16) & 32767UL) % (ulong)bound);
    }
}

public sealed record AttackBand(int StrictMinimumPercent, int Rolls);

public sealed record UnitProfile
{
    public string Id { get; init; } = "";
    public string Category { get; init; } = "";
    public string? CommanderAbility { get; init; }
    public UnitTypeRules? TypeRules { get; init; }
    public string Grade { get; init; } = "";
    public int MaxHealth { get; init; }
    public int Movement { get; init; }
    public int MinimumAttack { get; init; }
    public int MaximumAttack { get; init; }
    public int MinimumRange { get; init; } = 1;
    public int MaximumRange { get; init; } = 1;
    public IReadOnlyList<AttackBand> AttackBands { get; init; } = Array.Empty<AttackBand>();
    public IReadOnlyDictionary<string, float> DamageMultipliers { get; init; } = new Dictionary<string, float>();
    public IReadOnlyCollection<string> Traits { get; init; } = Array.Empty<string>();
    public IReadOnlyList<SkillSlot> SkillSlots { get; init; } = Array.Empty<SkillSlot>();
    public IReadOnlyList<string> LegacySkillOverrides { get; init; } = Array.Empty<string>();
    public int KillExperience { get; init; } = 1;
    public int IgnitionNumerator { get; init; }
    public int IgnitionDenominator { get; init; } = 1;

    public bool HasTrait(string trait) => Traits.Contains(trait);
    public void Validate()
    {
        if (FrozenUnitProfiles.IsValidated(this)) return;
        ValidateCore();
        FrozenUnitProfiles.Validated(this);
    }
    private void ValidateCore()
    {
        SkillSlot.Validate(SkillSlots);
        TypeRules?.Validate();
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Category) || CommanderAbility != null && string.IsNullOrWhiteSpace(CommanderAbility) || MaxHealth <= 0
            || Movement < 0 || MinimumAttack < 0 || MaximumAttack < 0 || MinimumRange < 0
            || MaximumRange < MinimumRange || AttackBands.Any(b => b.Rolls <= 0) || KillExperience < 0
            || IgnitionNumerator < 0 || IgnitionDenominator < 1)
            throw new RuleViolation("profile.invalid", $"Invalid unit profile: {Id}");
        if (AttackBands.Select(b => b.StrictMinimumPercent).Distinct().Count() != AttackBands.Count)
            throw new RuleViolation("profile.attack_bands", $"Duplicate thresholds: {Id}");
        if (DamageMultipliers.Any(p => float.IsNaN(p.Value) || float.IsInfinity(p.Value) || p.Value < 0))
            throw new RuleViolation("profile.multiplier", $"Invalid multiplier: {Id}");
    }
}

public sealed record Combatant
{
    public OrderCombatBonus? OrderCombat { get; init; }
    public TacticalCombatBonus? Tactical { get; init; }
    public bool GroundMobile { get; init; }
    public UnitAttributeModifiers? AttributeModifiers { get; init; }
    public int MaximumHealth => checked(Profile.MaxHealth + (AttributeModifiers?.Health ?? 0));
    public int MaximumRange => checked(Profile.MaximumRange + (AttributeModifiers?.Range ?? 0));
    public bool FoodExempt => AttributeModifiers?.FoodExempt == true;
    public bool IgnoreTerrain => AttributeModifiers?.IgnoreTerrain == true;
    public RuleUnitLocation? RuleLocation { get; init; }
    public UnitProfile Profile { get; init; } = new();
    public int Health { get; init; }
    public int Morale { get; init; }
    public int ConstructionTurns { get; init; }
    public IReadOnlyCollection<string> Skills { get; init; } = Array.Empty<string>();
    public IReadOnlyList<SkillSlot> SkillSlots { get; init; } = Array.Empty<SkillSlot>();
    public int Stars { get; init; }
    public IReadOnlyList<SkillStatus> Statuses { get; init; } = Array.Empty<SkillStatus>();
    public int AttackBonus { get; init; }
    public int DefenseBonus { get; init; }
    public int Armor { get; init; }
    public bool AtSea { get; init; }
    public bool FullAttackRolls { get; init; }
    public bool SeaImmunity { get; init; }
    public bool Geography { get; init; }
    public bool FireImmune { get; init; }
    public string? BuildingKind { get; init; }
    public float Evasion { get; init; }
    public float EvasionIgnoringBuilding { get; init; }
    public float TerrainEvasion { get; init; }
    public float BuildingEvasion { get; init; }
    public bool Has(string skill) => !Profile.LegacySkillOverrides.Contains(skill)
        && (Skills.Contains(skill) || Profile.SkillSlots.Any(s => s.Id == skill))
            || NativeSkillComposition.Has(NativeSkillComposition.Slots(this), skill);
    public void Validate()
    {
        if (FrozenCombatants.IsValidated(this)) return;
        PlanningScope.Validate(this, ValidateCore);
        FrozenCombatants.Validated(this);
    }
    private void ValidateCore()
    {
        PlanningScope.Validate(Profile, Profile.Validate);
        SkillSlot.Validate(Profile.SkillSlots.Concat(SkillSlots));
        if (Statuses == null || Statuses.Count > 64 || Statuses.Any(s => s == null || string.IsNullOrWhiteSpace(s.Id)
            || s.Id.Length > 128 || s.RemainingTurns is < 1 or > 1000 || s.Level < 1 || s.Stacks is < 1 or > 32)
            || Statuses.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() != Statuses.Count)
            throw new RuleViolation("combatant.status", "Invalid saved status");
        if (MaximumHealth < 1 || MaximumRange < Profile.MinimumRange || Health <= 0 || Health > MaximumHealth || Morale < -3 || Morale > sbyte.MaxValue || Stars < 0
            || ConstructionTurns < 0 || Evasion < 0 || Evasion > 1 || float.IsNaN(Evasion)
            || EvasionIgnoringBuilding < 0 || EvasionIgnoringBuilding > 1 || float.IsNaN(EvasionIgnoringBuilding))
            throw new RuleViolation("combatant.invalid", $"Invalid combatant: {Profile.Id}");
    }
}

public sealed record CombatResult(int DefenderDamage, int AttackerDamage, bool Counterattack,
    bool OffensiveProc, bool DefensiveProc, ulong RandomState, int RawDefenderDamage = -1, int RawAttackerDamage = -1);

public sealed record CombatRules
{
    public LegacySkillParameters? LegacySkills { get; init; }
    public int StarRollCap { get; init; } = 5;
    public int MinimumDamage { get; init; } = 1;
    public bool LegacySiegeRetaliationBuildingType { get; init; }
    public bool LethalStrikePreventsCounterattack { get; init; }
    public RuleEventBus? Extensions { get; init; }
}

// Original skill semantics live in this compatibility module, not a fixed registry.
public static partial class Ew4Combat
{
    public static string Skill(int legacyId) => "ew4.skill." + legacyId;

    public static int AttackCount(Combatant unit, RuleEventBus? extensions = null)
    {
        int percent = (int)((long)unit.Health * 100 / unit.MaximumHealth);
        if ((UnitTypes.Effect(unit.Profile, "infantry") && unit.Has(Skill(15))) || unit.FullAttackRolls || unit.OrderCombat?.FullStrength == true || SkillPresets.FullStrength(unit, extensions))
            percent = 100;
        return unit.Profile.AttackBands.Where(b => percent > b.StrictMinimumPercent)
            .OrderByDescending(b => b.StrictMinimumPercent).Select(b => b.Rolls).DefaultIfEmpty(1).First();
    }

    public static CombatResult Calculate(Combatant attacker, Combatant defender, int distance,
        Ew4Random random, CombatRules? configuration = null)
    {
        attacker.Validate();
        defender.Validate();
        var rules = configuration ?? new CombatRules();
        if (distance < 0 || rules.StarRollCap < 0 || rules.MinimumDamage < 1)
            throw new RuleViolation("combat.rules", "Invalid combat rules or distance");
        var callerRandom = random;
        random = new Ew4Random(random.State);
        var a = SkillPresets.OwnCombat(attacker, rules.Extensions);
        var d = SkillPresets.OwnCombat(defender, rules.Extensions);
        int ac = AttackCount(a, rules.Extensions), dc = AttackCount(d, rules.Extensions);
        if (rules.Extensions != null)
        {
            ac = Math.Max(1, checked((int)rules.Extensions.Modify("combat.attack_count", "attack_count_add", ac, a, d, random, distance)));
            dc = Math.Max(1, checked((int)rules.Extensions.Modify("combat.attack_count", "attack_count_add", dc, d, a, random, distance)));
        }
        bool counter = !a.Profile.HasTrait("no_retaliation") && !d.Profile.HasTrait("no_retaliation")
            && distance >= d.Profile.MinimumRange && distance <= d.MaximumRange
            && d.Morale != -3 && !(d.Profile.Category == "fort" && d.ConstructionTurns > 0);
        if (rules.Extensions != null) counter = counter && rules.Extensions.Modify("combat.counterattack", "counterattack", 1, a, d, random, distance) > 0;
        counter &= a.OrderCombat?.SuppressCounter != true;
        if (counter && SkillPresets.SuppressCounter(a, rules.Extensions, random)) counter = false;
        int am = MoraleModifier(a.Morale, ac), dm = MoraleModifier(d.Morale, dc);
        int aa = am + a.AttackBonus + Math.Min(ac, rules.StarRollCap) * a.Stars;
        int da = dm + d.AttackBonus + Math.Min(dc, rules.StarRollCap) * d.Stars;
        var skills = rules.LegacySkills ?? LegacySkillParameters.Default;
        bool offensive = a.Has(Skill(31)) && random.Next(100) < NativeSkillComposition.Value(a, 31, "percent", skills.Percent(31));
        bool defensive = d.Has(Skill(32)) && random.Next(100) < NativeSkillComposition.Value(d, 32, "percent", skills.Percent(32));
        int attack = Rolls(a, ac, offensive, random, skills);
        int dealt = Damage(a, d, aa + attack - Math.Min(0, dm) - d.DefenseBonus - d.Armor, false, rules, random, distance);
        if (defensive) dealt = rules.MinimumDamage;
        int rawDealt = dealt;
        dealt -= Math.Min(dealt / 2, d.OrderCombat?.RedirectCapacity ?? 0);
        if (d.OrderCombat?.Survive == true) dealt = Math.Min(dealt, d.Health - 1);
        if (rules.LethalStrikePreventsCounterattack && dealt >= d.Health) counter = false;
        int retaliation = counter ? Rolls(d, dc, false, random, skills) : 0;
        int taken = counter ? Damage(d, a, da + retaliation - Math.Min(0, am) - a.DefenseBonus - a.Armor, true, rules, random, distance) : 0;
        int rawTaken = taken;
        if (a.OrderCombat?.Survive == true) taken = Math.Min(taken, a.Health - 1);
        var result = new CombatResult(dealt, taken, counter, offensive, defensive, random.State,
            rawDealt == dealt ? -1 : rawDealt, rawTaken == taken ? -1 : rawTaken);
        callerRandom.Commit(random.State);
        return result;
    }

    private static int MoraleModifier(int morale, int rolls) =>
        rolls * (morale == 1 ? 1 : morale == -1 ? -1 : morale < -1 ? -2 : 0);

    public static (int Minimum, int Maximum) AttackBounds(Combatant unit, LegacySkillParameters? skillParameters = null)
    {
        var skills = skillParameters ?? LegacySkillParameters.Default;
        int Bonus(int id) => checked((int)NativeSkillComposition.Value(unit, id, "bonus", skills.Bonus(id)));
        int lower, upper;
        if (unit.Profile.TypeRules == null)
        {
            int? lowerSkill = unit.Profile.Category switch { "infantry" => 13, "cavalry" when unit.Profile.CommanderAbility != "tyej.armor" => 11, "artillery" => 7, _ => null };
            int? upperSkill = unit.Profile.Category switch { "infantry" => 12, "cavalry" when unit.Profile.CommanderAbility != "tyej.armor" => 10, "artillery" => 8, _ => null };
            lower = lowerSkill.HasValue && unit.Has(Skill(lowerSkill.Value)) ? Bonus(lowerSkill.Value) : 0;
            upper = upperSkill.HasValue && unit.Has(Skill(upperSkill.Value)) ? Bonus(upperSkill.Value) : 0;
        }
        else
        {
            lower = UnitTypes.AttackSkills(unit.Profile, false).Where(id => unit.Has(Skill(id))).Sum(Bonus);
            upper = UnitTypes.AttackSkills(unit.Profile, true).Where(id => unit.Has(Skill(id))).Sum(Bonus);
        }
        int min = checked(unit.Profile.MinimumAttack + lower), max = checked(unit.Profile.MaximumAttack + upper);
        min = checked(min + (unit.OrderCombat?.LowerAttack ?? 0));
        max = checked(max + (unit.OrderCombat?.UpperAttack ?? 0));
        return (min, Math.Max(min, max));
    }

    private static int Rolls(Combatant unit, int count, bool maximumRoll, Ew4Random random, LegacySkillParameters skills)
    {
        var (min, max) = AttackBounds(unit, skills);
        int total = 0;
        for (int i = 0; i < count; i++)
            total = checked(total + (max <= min ? min : maximumRoll ? max : Math.Max(random.Next(checked(max + 1)), min)));
        return total;
    }

    private static int Damage(Combatant source, Combatant target, int raw, bool retaliation, CombatRules rules, Ew4Random random, int distance)
    {
        float factor = target.Profile.TypeRules == null ? DamageFactor(source, target, target.Profile.Category,
            target.Profile.Category, retaliation, rules) : 1;
        bool ignore = UnitTypes.IgnoresEvasion(source) || source.OrderCombat?.IgnoreEvasion == true;
        float evasion = ignore ? 0 : source.Has(Skill(29)) && target.BuildingKind != null ? target.EvasionIgnoringBuilding : target.Evasion;
        if (!ignore && source.OrderCombat is { } order)
        {
            float terrain = target.TerrainEvasion, building = target.BuildingEvasion;
            evasion = Math.Max(0, evasion - terrain * (float)order.IgnoreTerrain - building * (float)order.IgnoreBuilding);
        }
        float combined = factor * (1f - evasion);
        double damage = Math.Max(rules.MinimumDamage, checked((int)(raw * combined)));
        double basisDamage = damage, outgoing = damage;
        if (target.Profile.TypeRules != null)
        {
            (basisDamage, outgoing) = TypedOutgoingDamage(source, target, raw, evasion, retaliation, rules, random, distance);
            damage = outgoing;
            if (rules.Extensions is { } extensions)
            {
                damage = extensions.ModifyFiltered("combat.modify_damage", "damage_multiplier", damage, source, target, random, distance, false);
                outgoing = damage = extensions.ModifyFiltered("combat.modify_damage", "damage_add", damage, source, target, random, distance, false);
                damage = TypedIncomingDamage(source, target, damage, extensions, random, distance);
                damage = extensions.ModifyFiltered("combat.modify_incoming_damage", "damage_multiplier", damage, target, source, random, distance, false);
                damage = extensions.ModifyFiltered("combat.modify_incoming_damage", "damage_add", damage, target, source, random, distance, false);
            }
        }
        else if (rules.Extensions != null)
        {
            damage = rules.Extensions.Modify("combat.modify_damage", "damage_multiplier", damage, source, target, random, distance);
            damage = rules.Extensions.Modify("combat.modify_damage", "damage_add", damage, source, target, random, distance);
            outgoing = damage;
            damage = rules.Extensions.Modify("combat.modify_incoming_damage", "damage_multiplier", damage, target, source, random, distance);
            damage = rules.Extensions.Modify("combat.modify_incoming_damage", "damage_add", damage, target, source, random, distance);
        }
        if (source.Tactical != null || target.Tactical != null || source.OrderCombat != null || target.OrderCombat != null)
        {
            double attack = Math.Min(.35, (source.Tactical?.Attack ?? 0) + (retaliation ? source.OrderCombat?.CounterAttack ?? 0
                : (source.Tactical?.FirstAttack ?? 0) + (source.OrderCombat?.Attack ?? 0)));
            double defense = (target.Tactical?.Defense ?? 0) + (retaliation ? target.OrderCombat?.CounterDefense ?? 0 : target.OrderCombat?.Defense ?? 0);
            if (!retaliation && source.GroundMobile && target.Tactical is { Evasion: > 0 } shield)
            {
                double extra = Math.Min(shield.Evasion, Math.Max(0, shield.EvasionCeiling - target.Evasion));
                if (ignore) extra *= shield.IgnoreRetention;
                defense = Math.Max(defense, evasion >= 1 ? 0 : extra / (1 - evasion));
            }
            defense = Math.Min(.25, defense);
            double genericAttack = outgoing / basisDamage + (retaliation ? source.OrderCombat?.GenericCounterAttack ?? 0 : source.OrderCombat?.GenericAttack ?? 0);
            double genericDefense = (outgoing > 0 ? damage / outgoing : 1) - (retaliation ? target.OrderCombat?.GenericCounterDefense ?? 0 : target.OrderCombat?.GenericDefense ?? 0);
            double gain = Math.Min(1, genericAttack) * (1 + Math.Min(.5, Math.Max(0, genericAttack - 1) + attack));
            double protection = Math.Max(1, genericDefense) * (1 - Math.Min(.4, Math.Max(0, 1 - genericDefense) + defense));
            damage = Math.Round(basisDamage * gain * protection * (retaliation ? 1 : 1 - (source.Tactical?.MainAttackPenalty ?? 0)), 9);
        }
        damage = SkillPresets.Damage(source, target, damage, retaliation, distance, rules.Extensions, random);
        return Math.Max(rules.MinimumDamage, checked((int)damage));
    }
}
