using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Ew4.Core;

public sealed record UnitTypeDefinition(string Id, string NameKey, string Ability, string DamageCategory);

// Declarative reducers are deliberately independent for stars and damage.
public sealed record TypeAggregation
{
    public string Mode { get; init; } = "primary";
    public IReadOnlyDictionary<string, double> Weights { get; init; } = new Dictionary<string, double>();
    public void Validate(IReadOnlyList<UnitTypeDefinition> types)
    {
        if (Mode is not ("primary" or "max" or "weighted" or "sum") || Weights == null
            || Weights.Any(p => !types.Any(t => t.Id == p.Key) || !double.IsFinite(p.Value) || p.Value <= 0)
            || Mode != "weighted" && Weights.Count != 0
            || Mode == "weighted" && (Weights.Count != types.Count || !double.IsFinite(Weights.Values.Sum())))
            throw new RuleViolation("unit_types.reducer", "Invalid reducer or type weights");
    }
    public double Reduce(IEnumerable<(string Type, double Value)> values, string? primaryType = null)
    {
        var entries = values.ToArray();
        if (entries.Length == 0) throw new RuleViolation("unit_types.reducer", "Cannot reduce an empty type set");
        double result;
        if (Mode == "weighted")
        {
            double weight = entries.Sum(p => Weights[p.Type]);
            if (!double.IsFinite(weight) || weight <= 0)
                throw new RuleViolation("unit_types.reducer", "Matched types have no positive weight");
            result = entries.Sum(p => p.Value * (Weights[p.Type] / weight));
        }
        else result = Mode == "primary" ? entries.First(p => primaryType == null || p.Type == primaryType).Value
            : Mode == "sum" ? entries.Sum(p => p.Value) : entries.Max(p => p.Value);
        if (!double.IsFinite(result) || result < 0 || result > int.MaxValue)
            throw new RuleViolation("unit_types.value", "Combined type value is outside the supported range");
        return result;
    }
    internal TypeAggregation Copy() => this with { Weights = new ReadOnlyDictionary<string, double>(
        Weights.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)) };
}

public sealed record UnitTypeRules
{
    public string PrimaryType { get; init; } = "";
    public IReadOnlyList<string>? PrimaryTypes { get; init; }
    public IReadOnlyList<UnitTypeDefinition> Types { get; init; } = Array.Empty<UnitTypeDefinition>();
    public TypeAggregation Stars { get; init; } = new();
    public TypeAggregation Counters { get; init; } = new();
    public TypeAggregation PrimaryStars { get; init; } = new() { Mode = "max" };
    public TypeAggregation PrimaryCounters { get; init; } = new() { Mode = "max" };
    public string CounterScope { get; init; } = "matched";
    public string StarRounding { get; init; } = "floor";
    public string CategoryEffects { get; init; } = "stack";

    public static bool ValidId(string? id) => id is { Length: > 0 and <= 128 }
        && id.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '_' or '-');
    public bool IsPrimary(string id) => PrimaryTypes == null ? PrimaryType == id : PrimaryTypes.Contains(id);
    public TypeAggregation CounterReducer() => Counters.Mode == "primary" ? PrimaryCounters : Counters;
    public void Validate()
    {
        if (Types == null || Types.Count is < 1 or > 32 || Types.Any(t => t == null || !ValidId(t.Id)
                || string.IsNullOrWhiteSpace(t.NameKey) || t.NameKey.Length > 128 || !ValidId(t.Ability) || !ValidId(t.DamageCategory))
            || Types.Select(t => t.Id).Distinct(StringComparer.Ordinal).Count() != Types.Count || !Types.Any(t => t.Id == PrimaryType)
            || PrimaryTypes != null && (PrimaryTypes.Count is < 1 or > 32 || PrimaryTypes[0] != PrimaryType
                || PrimaryTypes.Distinct(StringComparer.Ordinal).Count() != PrimaryTypes.Count || PrimaryTypes.Any(id => !Types.Any(t => t.Id == id)))
            || Stars == null || Counters == null || CounterScope is not ("matched" or "all")
            || PrimaryStars == null || PrimaryCounters == null || PrimaryStars.Mode == "primary" || PrimaryCounters.Mode == "primary"
            || StarRounding is not ("floor" or "nearest" or "ceiling") || CategoryEffects is not ("stack" or "primary"))
            throw new RuleViolation("unit_types.configuration", "Invalid unit types or combination policy");
        Stars.Validate(Types); Counters.Validate(Types);
        var mains = Types.Where(t => IsPrimary(t.Id)).ToArray();
        PrimaryStars.Validate(mains); PrimaryCounters.Validate(mains);
    }
    public int CommanderStars(Commander commander)
    {
        var selected = Stars.Mode == "primary" ? Types.Where(t => IsPrimary(t.Id)) : Types;
        double value = (Stars.Mode == "primary" ? PrimaryStars : Stars).Reduce(selected.Select(t => (t.Id, (double)commander.Stars.GetValueOrDefault(t.Ability))));
        return checked((int)(StarRounding == "ceiling" ? Math.Ceiling(value)
            : StarRounding == "nearest" ? Math.Round(value, MidpointRounding.AwayFromZero) : Math.Floor(value)));
    }
    internal UnitTypeRules Copy() => this with { Types = Array.AsReadOnly(Types.ToArray()),
        PrimaryTypes = PrimaryTypes == null ? null : Array.AsReadOnly(PrimaryTypes.ToArray()),
        Stars = Stars.Copy(), Counters = Counters.Copy(), PrimaryStars = PrimaryStars.Copy(), PrimaryCounters = PrimaryCounters.Copy() };
}

public static class UnitTypes
{
    public static IEnumerable<string> Ids(UnitProfile profile) => profile.TypeRules == null
        ? new[] { profile.Category } : profile.TypeRules.Types.Select(t => t.Id);
    public static bool Has(UnitProfile profile, string type) => profile.TypeRules == null
        ? profile.Category == type : profile.TypeRules.Types.Any(t => t.Id == type);
    public static bool Any(UnitProfile profile, IEnumerable<string> types) => profile.TypeRules == null
        ? types.Contains(profile.Category) : types.Any(t => Has(profile, t));
    public static bool Effect(UnitProfile profile, string type) => profile.TypeRules?.CategoryEffects == "primary"
        ? profile.TypeRules.IsPrimary(type) : Has(profile, type);
    public static IEnumerable<int> AttackSkills(UnitProfile profile, bool upper) =>
        new[] { ("infantry", upper ? 12 : 13), ("cavalry", upper ? 10 : 11), ("artillery", upper ? 8 : 7) }
            .Where(p => Effect(profile, p.Item1) && (p.Item1 != "cavalry" || profile.CommanderAbility != "tyej.armor"))
            .Select(p => p.Item2);
    public static bool IgnoresEvasion(Combatant unit) => Effect(unit.Profile, "infantry") && unit.Has(Ew4Combat.Skill(14))
        || Effect(unit.Profile, "cavalry") && unit.Profile.CommanderAbility != "tyej.armor" && unit.Has(Ew4Combat.Skill(9))
        || Effect(unit.Profile, "artillery") && unit.Has(Ew4Combat.Skill(5));
}
