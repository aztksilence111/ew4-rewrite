using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public sealed record UnitLayerProfile
{
    public string Layer { get; init; } = "surface";
    public int MovementCost { get; init; } = 1;
    public IReadOnlyList<string>? Occupies { get; init; }
    public IReadOnlyList<string> AttackLayers { get; init; } = new[] { "surface" };
    public IReadOnlyList<string>? CounterattackLayers { get; init; }
    public IReadOnlyList<string>? TargetCategories { get; init; }
}

public sealed record UnitLayerRules
{
    public bool Enabled { get; init; }
    public int SurfaceCapacity { get; init; } = 1;
    public int AirCapacity { get; init; } = 1;
    public IReadOnlyDictionary<string, UnitLayerProfile> Profiles { get; init; } = new Dictionary<string, UnitLayerProfile>();

    public void Validate()
    {
        static bool Layers(IReadOnlyList<string>? layers) => layers != null && layers.Count <= 2
            && layers.All(l => l is "surface" or "air") && layers.Distinct(StringComparer.Ordinal).Count() == layers.Count;
        if (SurfaceCapacity is < 1 or > 32 || AirCapacity is < 1 or > 32 || Profiles == null
            || Profiles.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value == null || p.Value.Layer is not ("surface" or "air") || p.Value.MovementCost is < 1 or > 32
                || !Layers(p.Value.AttackLayers) || p.Value.CounterattackLayers != null && !Layers(p.Value.CounterattackLayers)))
            throw new RuleViolation("layers.configuration", "Invalid unit layers, capacities or target layers");
        if (Profiles.Values.Any(p => p.Occupies != null && (!Layers(p.Occupies) || !p.Occupies.Contains(p.Layer))))
            throw new RuleViolation("layers.configuration", "Occupied layers must include the primary layer");
        if (Profiles.Values.Any(p => p.TargetCategories != null && (p.TargetCategories.Count > 64
            || p.TargetCategories.Distinct(StringComparer.Ordinal).Count() != p.TargetCategories.Count
            || p.TargetCategories.Any(c => !UnitTypeRules.ValidId(c)))))
            throw new RuleViolation("layers.configuration", "Invalid attack target categories");
    }

    public UnitLayerRules Copy() => this with { Profiles = Profiles.ToDictionary(p => p.Key, p => p.Value with {
        Occupies = p.Value.Occupies?.ToArray(), AttackLayers = p.Value.AttackLayers.ToArray(), CounterattackLayers = p.Value.CounterattackLayers?.ToArray(), TargetCategories = p.Value.TargetCategories?.ToArray()
    }, StringComparer.Ordinal) };
}

public static class WorldUnitLayers
{
    private static readonly IReadOnlyList<string> surfaceLayer = Array.AsReadOnly(new[] { "surface" });
    private static readonly IReadOnlyList<string> airLayer = Array.AsReadOnly(new[] { "air" });
    public static bool Enabled(WorldState world) => world.UnitLayers?.Enabled == true;
    public static string Layer(WorldState world, UnitProfile profile) => Enabled(world)
        && world.UnitLayers!.Profiles.TryGetValue(profile.Id, out var policy) ? policy.Layer : "surface";
    public static bool Air(WorldState world, UnitState unit) => Air(world, unit.Combatant.Profile);
    public static bool Air(WorldState world, UnitProfile profile) => Layer(world, profile) == "air";
    public static IReadOnlyList<string> Occupies(WorldState world, UnitProfile profile)
    {
        if (Enabled(world) && world.UnitLayers!.Profiles.TryGetValue(profile.Id, out var policy) && policy.Occupies != null)
            return policy.Occupies;
        string layer = Layer(world, profile);
        return layer == "surface" ? surfaceLayer : layer == "air" ? airLayer : new[] { layer };
    }
    public static bool Composite(WorldState world, UnitProfile profile) => Occupies(world, profile).Count > 1;
    public static bool Same(WorldState world, UnitState first, UnitState second)
    {
        var other = Occupies(world, second.Combatant.Profile);
        foreach (string layer in Occupies(world, first.Combatant.Profile))
            if (other.Contains(layer)) return true;
        return false;
    }
    public static bool GroundAt(WorldState world, UnitProfile profile, int cell) => Occupies(world, profile).Contains("surface")
        && (!Air(world, profile) || !world.Cells[cell].Terrain.Sea && world.Cells[cell].Terrain.CanTraverse());
    public static IEnumerable<UnitState> Surface(WorldState world) => world.Units.Where(u => GroundAt(world, u.Combatant.Profile, u.Cell));
    public static bool ValidTerrain(WorldState world, UnitProfile profile, int cell) => cell >= 0 && cell < world.Cells.Count
        && (Air(world, profile) ? world.Cells[cell].Terrain.Active : world.Cells[cell].Terrain.CanTraverse());
    public static int Capacity(WorldState world, UnitProfile profile) => !Enabled(world) ? world.Limits.UnitsPerCell
        : Air(world, profile) ? world.UnitLayers!.AirCapacity : world.UnitLayers!.SurfaceCapacity;
    public static int Capacity(WorldState world, string layer) => !Enabled(world) ? world.Limits.UnitsPerCell
        : layer == "air" ? world.UnitLayers!.AirCapacity : world.UnitLayers!.SurfaceCapacity;
    public static bool HasSpace(WorldState world, UnitProfile profile, string owner, int cell, string? except = null)
    {
        var queries = PlanningScope.Queries(world);
        string camp = queries?.Factions.GetValueOrDefault(owner)?.Camp ?? world.Factions.Single(f => f.Id == owner).Camp;
        var local = queries == null ? world.Units.Where(u => u.Cell == cell)
            : queries.Occupants.GetValueOrDefault(cell) ?? Array.Empty<UnitState>();
        foreach (string layer in Occupies(world, profile))
        {
            int count = 0;
            foreach (var unit in local)
            {
                if (unit.Id == except || !Occupies(world, unit.Combatant.Profile).Contains(layer)) continue;
                if (++count >= Capacity(world, layer) || (queries?.Factions.GetValueOrDefault(unit.Owner)?.Camp
                    ?? world.Factions.Single(f => f.Id == unit.Owner).Camp) != camp) return false;
            }
        }
        return true;
    }
    public static bool CanAttack(WorldState world, UnitState source, UnitState target, bool counterattack = false)
    {
        return !Enabled(world) || AttackLayer(world, source, target, counterattack) != null;
    }
    public static string? AttackLayer(WorldState world, UnitState source, UnitState target, bool counterattack = false)
    {
        if (Enabled(world) && world.UnitLayers!.Profiles.TryGetValue(source.Combatant.Profile.Id, out var restrictions)
            && restrictions.TargetCategories != null && !UnitTypes.Any(target.Combatant.Profile, restrictions.TargetCategories)) return null;
        var layers = world.UnitLayers?.Profiles.TryGetValue(source.Combatant.Profile.Id, out var policy) == true
            ? counterattack ? policy.CounterattackLayers ?? policy.AttackLayers : policy.AttackLayers : new[] { "surface" };
        bool sourceAtSea = Composite(world, source.Combatant.Profile) && world.Cells[source.Cell].Terrain.Sea;
        bool targetAtSea = Composite(world, target.Combatant.Profile) && world.Cells[target.Cell].Terrain.Sea;
        return layers.FirstOrDefault(layer => Occupies(world, target.Combatant.Profile).Contains(layer)
            && !(layer == "surface" && (sourceAtSea || targetAtSea)));
    }
}
