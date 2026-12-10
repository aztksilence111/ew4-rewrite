using Ew4.Core;
using Ew4.Legacy;
using System.Text.Json;

namespace Ew4.Client;

public sealed partial class ClientContent
{
    private IReadOnlyDictionary<string, string[]> conquestSelectionCountries = new Dictionary<string, string[]>();
    private void LoadConquestSelection()
    {
        byte[] bytes;
        try { bytes = read("rewrite/conquest-selection.json"); }
        catch (FileNotFoundException) { return; }
        catch (DirectoryNotFoundException) { return; }
        using var file = JsonDocument.Parse(bytes);
        if (file.RootElement.GetProperty("schema").GetInt32() != 1)
            throw new RuleViolation("preview.selection", "Unsupported conquest selection schema");
        var rules = file.RootElement.GetProperty("scenarios").Deserialize<Dictionary<string, string[]>>()!;
        foreach (var (id, countries) in rules)
        {
            if (!Scenarios.Any(s => s.Id == id && s.Mode == 2) || countries.Length == 0 || countries.Distinct().Count() != countries.Length)
                throw new RuleViolation("preview.selection", "Invalid conquest country selection: " + id);
            var sources = Battle(id).Factions;
            if (countries.Any(c => !sources.Any(f => Countries.Canonical(f.CountryId) == c && f.Camp != 4)))
                throw new RuleViolation("preview.selection", "Selection references an absent or neutral country: " + id);
        }
        conquestSelectionCountries = rules;
    }
    public bool ConquestCountrySelectable(string scenario, LegacyFaction faction) => faction.Camp != 4
        && (!conquestSelectionCountries.TryGetValue(scenario, out var countries) || countries.Contains(Countries.Canonical(faction.CountryId)));
    public void ValidateConquestCountrySelection(string scenario, string? country)
    {
        if (!conquestSelectionCountries.ContainsKey(scenario)) return;
        if (country == null || !Battle(scenario).Factions.Any(f => Countries.Canonical(f.CountryId) == Countries.Canonical(country)
            && ConquestCountrySelectable(scenario, f)))
            throw new RuleViolation("preview.selection", "请选择地图内开放的势力");
    }
    // Read BTL ownership without starting a session, evaluating events or using RNG.
    public object ConquestPreview(string id)
    {
        if (!Scenarios.Any(s => s.Id == id && s.Mode == 2))
            throw new RuleViolation("preview.scenario", "请选择征服剧本");
        var battle = Battle(id);
        var map = Extensions.Geography.Apply(MapNames[battle.MapId],
            LegacyMapDefinitions.Import(Maps[battle.MapId], Catalogs.Terrain, "preview." + id, id),
            Catalogs.Terrain.MovementCosts["mountain"]);
        var ids = battle.Factions.Select(f => Countries.Canonical(f.CountryId)).ToArray();
        if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
            throw new RuleViolation("preview.factions", "地图选势力需要各参战势力使用独立标识");
        var imported = LegacyScenarioMap.Import(map, battle, ids, LegacyBuildingCatalog.Kinds,
            LegacyRecruitmentCatalog.InstallationKinds,
            scenarioCityNames.GetValueOrDefault(id) ?? Cities, Catalogs.Buildings);
        var cells = imported.Cells;
        var sites = battle.EffectiveSites.ToDictionary(s => (int)s.Cell);
        var grid = new HexMap(map.Width, map.Height);
        int? Center(string owner)
        {
            // Prefer the largest landmass; keep the flag inside its own actual hexes.
            var remaining = Enumerable.Range(0, cells.Count)
                .Where(i => cells[i].Owner == owner && cells[i].Terrain.Active && !cells[i].Terrain.Sea).ToHashSet();
            var largest = new List<int>();
            while (remaining.Count > 0)
            {
                var component = new List<int>(); var queue = new Queue<int>();
                int first = remaining.Min(); remaining.Remove(first); queue.Enqueue(first);
                while (queue.TryDequeue(out int cell))
                {
                    component.Add(cell);
                    for (int d = 0; d < 6; d++)
                    {
                        int next = grid.Neighbor(cell, d);
                        if (remaining.Remove(next)) queue.Enqueue(next);
                    }
                }
                if (component.Count > largest.Count) largest = component;
            }
            if (largest.Count == 0) return null;
            double x = largest.Average(i => i % map.Width * 64 + (i / map.Width % 2) * 32);
            double y = largest.Average(i => i / map.Width * 54 - 18);
            return largest.MinBy(i => Math.Pow(i % map.Width * 64 + (i / map.Width % 2) * 32 - x, 2)
                + Math.Pow(i / map.Width * 54 - 18 - y, 2));
        }
        string? BuildingImage(int i, CellState c)
        {
            if (c.BuildingKind == "city" && sites.TryGetValue(i, out var site)
                && Catalogs.Buildings.Capitals.TryGetValue(site.State8, out var capital)) return capital.Image;
            return Catalogs.Buildings.Definitions.Values.FirstOrDefault(d => d.Kind == c.BuildingKind)
                ?.Levels.ElementAtOrDefault(Math.Max(0, c.BuildingLevel - 1))?.Image;
        }
        return new
        {
            scenario = id, map = MapNames[battle.MapId], map.Width, map.Height, revision = 0,
            cameraBounds = new { left = battle.Left * 64 - 52, top = (battle.Top - 1) * 54 - 20,
                width = battle.Width * 64 + 72, height = (battle.Height - 1) * 54 + 112 },
            units = Array.Empty<object>(), playerFaction = (string?)null, activeFaction = (string?)null,
            factions = battle.Factions.Select((f, index) => new
            {
                id = ids[index], country = ids[index], name = CountryName(f.CountryId),
                camp = "ew4.camp." + f.Camp, playable = ConquestCountrySelectable(id, f), center = Center(ids[index]),
                flag = Country(f.CountryId)?.Flag ?? f.Variant, flagImage = Country(f.CountryId)?.FlagImage,
                color = Country(f.CountryId)?.Color is string color ? ScenarioFactions.PackedColor(color) : f.Color,
                f.Resources, unitCount = battle.Armies.Count(a => cells[a.Cell].Owner == ids[index]),
                commanders = battle.Armies.Where(a => cells[a.Cell].Owner == ids[index] && a.Commander >= 0)
                    .Select(a => Catalogs.Runtime.Commanders.GetValueOrDefault(a.Commander)?.Definition.DisplayName)
                    .OfType<string>().Distinct().ToArray()
            }).ToArray(),
            cells = cells.Select((c, i) => new
            {
                c.Owner, c.Name, c.BuildingKind, c.BuildingLevel, c.Terrain.Active, c.Terrain.Sea,
                c.InstallationKind, c.Environment, objective = false, objectiveMarker = 0,
                geographyType = GeographyCatalog.Type(c.Terrain),
                geographySprite = GeographyCatalog.Type(c.Terrain) == "none" ? null
                    : Extensions.Geography.Visual(GeographyCatalog.Type(c.Terrain)).Sprites[i % Extensions.Geography.Visual(GeographyCatalog.Type(c.Terrain)).Sprites.Length],
                bridgeEdges = c.Terrain.BridgeEdges,
                bridgeStyle0 = sites.GetValueOrDefault(i)?.BridgeStyle0 ?? 0,
                bridgeStyle1 = sites.GetValueOrDefault(i)?.BridgeStyle1 ?? 0,
                bridgeStyle2 = sites.GetValueOrDefault(i)?.BridgeStyle2 ?? 0,
                buildingImage = BuildingImage(i, c), buildingStyle = sites.GetValueOrDefault(i)?.State7 ?? 1,
                buildingConstructionTurns = 0
            }).ToArray()
        };
    }
}
