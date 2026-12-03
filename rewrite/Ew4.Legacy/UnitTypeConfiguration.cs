using System.Text.Json;
using System.Text.Json.Nodes;
using Ew4.Core;

namespace Ew4.Legacy;

public sealed record ModUnitType(string NameKey, string Ability, string? DamageCategory = null);
public sealed record ModUnitTypeProfile
{
    public string? PrimaryType { get; init; }
    public string[]? PrimaryTypes { get; init; }
    public string? PhysicalCategory { get; init; }
    public string[] Types { get; init; } = [];
    public string[] SecondaryTypes { get; init; } = [];
    public TypeAggregation Stars { get; init; } = new();
    public TypeAggregation Counters { get; init; } = new();
    public TypeAggregation PrimaryStars { get; init; } = new() { Mode = "max" };
    public TypeAggregation PrimaryCounters { get; init; } = new() { Mode = "max" };
    public string CounterScope { get; init; } = "matched";
    public string StarRounding { get; init; } = "floor";
    public string CategoryEffects { get; init; } = "stack";
}
public sealed record UnitTypeConfiguration
{
    public int Schema { get; init; }
    public Dictionary<string, ModUnitType> Types { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, ModUnitTypeProfile> Profiles { get; init; } = new(StringComparer.Ordinal);
    public static readonly string[] Builtins = ["infantry", "cavalry", "artillery", "naval", "fort"];

    private UnitTypeRules Expand(ModUnitTypeProfile p, string primary) => new() {
        PrimaryType = primary,
        PrimaryTypes = p.PrimaryTypes ?? [primary],
        Types = (p.PrimaryTypes ?? [primary]).Concat(p.Types).Concat(p.SecondaryTypes).Distinct(StringComparer.Ordinal)
            .Select(id => Builtins.Contains(id) ? new UnitTypeDefinition(id, id, id, id)
            : Types.TryGetValue(id, out var t) ? new(id, t.NameKey, t.Ability, t.DamageCategory ?? id)
            : throw new RuleViolation("unit_types.reference", "Unknown unit type: " + id)).ToArray(),
        Stars = p.Stars, Counters = p.Counters, CounterScope = p.CounterScope,
        PrimaryStars = p.PrimaryStars, PrimaryCounters = p.PrimaryCounters,
        StarRounding = p.StarRounding, CategoryEffects = p.CategoryEffects
    };
    public void Validate(CommanderAbilityConfiguration? abilities)
    {
        var known = Builtins.Concat(abilities?.Abilities.Select(a => a.Id) ?? []).ToHashSet(StringComparer.Ordinal);
        if (Schema != 1 || Types == null || Profiles == null || Types.Count > 32 || Profiles.Count > 8192
            || Types.Any(p => !UnitTypeRules.ValidId(p.Key) || !p.Key.Contains('.') || Builtins.Contains(p.Key) || p.Value == null
                || string.IsNullOrWhiteSpace(p.Value.NameKey) || p.Value.NameKey.Length > 128 || !known.Contains(p.Value.Ability)
                || p.Value.DamageCategory != null && !UnitTypeRules.ValidId(p.Value.DamageCategory))
            || Profiles.Any(p => !UnitTypeRules.ValidId(p.Key) || p.Value == null || p.Value.Types == null || p.Value.SecondaryTypes == null
                || p.Value.Types.Length > 32 || p.Value.SecondaryTypes.Length > 32
                || p.Value.Types.Any(t => !UnitTypeRules.ValidId(t)) || p.Value.SecondaryTypes.Any(t => !UnitTypeRules.ValidId(t))
                || p.Value.PrimaryType != null && !UnitTypeRules.ValidId(p.Value.PrimaryType)
                || p.Value.PrimaryType != null && p.Value.PrimaryTypes != null
                || p.Value.PrimaryTypes != null && (p.Value.PrimaryTypes.Length is < 1 or > 32
                    || p.Value.PrimaryTypes.Distinct(StringComparer.Ordinal).Count() != p.Value.PrimaryTypes.Length
                    || p.Value.PrimaryTypes.Any(t => !UnitTypeRules.ValidId(t)))
                || p.Value.PhysicalCategory != null && !Builtins.Contains(p.Value.PhysicalCategory)
                || p.Value.Types.Distinct(StringComparer.Ordinal).Count() != p.Value.Types.Length
                || p.Value.SecondaryTypes.Distinct(StringComparer.Ordinal).Count() != p.Value.SecondaryTypes.Length
                || p.Value.Types.Intersect(p.Value.SecondaryTypes).Any()))
            throw new RuleViolation("unit_types.configuration", "Invalid unit types, abilities or profile bindings");
        // The catalog supplies an omitted primary type; validate the complete
        // reducers after resolving that reference in Patch.
        foreach (var p in Profiles.Values)
        {
            foreach (string id in p.Types.Concat(p.SecondaryTypes))
                if (!Builtins.Contains(id) && !Types.ContainsKey(id))
                    throw new RuleViolation("unit_types.reference", "Unknown unit type: " + id);
            if (p.PrimaryType != null || p.PrimaryTypes != null) Expand(p, p.PrimaryType ?? p.PrimaryTypes![0]).Validate();
        }
    }
    internal void Patch(JsonObject catalog)
    {
        var units = catalog["profiles"]!.AsArray().ToDictionary(p => (string)p!["id"]!, StringComparer.Ordinal);
        foreach (var (id, policy) in Profiles)
        {
            if (!units.TryGetValue(id, out var unit)) throw new RuleViolation("unit_types.reference", "Unknown unit profile: " + id);
            string primary = policy.PrimaryTypes?.FirstOrDefault() ?? policy.PrimaryType ?? (string)unit!["category"]!;
            if (policy.SecondaryTypes.Intersect(policy.PrimaryTypes ?? [primary]).Any())
                throw new RuleViolation("unit_types.configuration", "Primary type cannot also be a secondary type");
            var expanded = Expand(policy, primary);
            expanded.Validate();
            if (policy.PhysicalCategory != null) unit!["category"] = policy.PhysicalCategory;
            // Every potential attacker must be able to price every new target type.
            foreach (var type in expanded.Types)
                foreach (var attacker in units.Values)
                    if (attacker!["damage_multipliers"]?[type.Id] == null && attacker["damage_multipliers"]?[type.DamageCategory] == null)
                        throw new RuleViolation("unit_types.multiplier", "Missing counter table for " + type.Id + " on " + (string)attacker["id"]!);
            unit!["unit_types"] = JsonSerializer.SerializeToNode(expanded, ExtensionLoader.Json);
        }
    }
}
