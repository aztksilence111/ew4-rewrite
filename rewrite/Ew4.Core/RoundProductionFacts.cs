using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Ew4.Core;

// Static qualification inputs only. Occupants, resources, prices and random
// selection are evaluated in their original order on the current world.
internal sealed class RoundProductionFacts
{
    internal sealed record View(long Unknown, long Assets, int[] ActiveCells, int[] RecruitmentSites, HashSet<string> BuildingKinds);
    private readonly Dictionary<string, View> owners = new(StringComparer.Ordinal);
    private sealed record ConstructionView(long Unknown, RecruitmentConstructionIndex Index);
    private readonly ConditionalWeakTable<ModConstructionRules, ConstructionView> construction = new();
    internal RecruitmentConstructionIndex Construction(ModConstructionRules rules, PlanningVersions versions)
    {
        if (construction.TryGetValue(rules, out var cached) && cached.Unknown == versions.Unknown)
        { RuleMetrics.Count("ai.production.constructionIndexReuse"); return cached.Index; }
        var index = new RecruitmentConstructionIndex(rules);
        construction.AddOrUpdate(rules, new(versions.Unknown, index));
        RuleMetrics.Count("ai.production.constructionIndexBuilds");
        return index;
    }
    internal void ConstructionCopied(ModConstructionRules source, ModConstructionRules copy, PlanningVersions versions)
    {
        if (construction.TryGetValue(source, out var cached) && cached.Unknown == versions.Unknown)
            construction.AddOrUpdate(copy, new(cached.Unknown, cached.Index.ForCopy(copy)));
    }
    internal View Get(WorldState world, PlanningQueries queries, PlanningVersions versions, string owner)
    {
        long assets = versions.Version(new("assets", owner));
        if (owners.TryGetValue(owner, out var cached) && cached.Unknown == versions.Unknown && cached.Assets == assets)
        { RuleMetrics.Count("ai.production.staticQualificationReuse"); return cached; }
        var active = new List<int>(); var sites = new List<int>(); var buildings = new HashSet<string>(StringComparer.Ordinal);
        if (queries.OwnedCells.TryGetValue(owner, out var cells))
            foreach (int index in cells)
            {
                var cell = world.Cells[index];
                if (cell.Terrain.Active) active.Add(index);
                if (cell.Terrain.Active && cell.BuildingKind != null) sites.Add(index);
                if (cell.BuildingKind != null) buildings.Add(cell.BuildingKind);
            }
        var view = new View(versions.Unknown, assets, active.ToArray(), sites.ToArray(), buildings);
        owners[owner] = view; RuleMetrics.Count("ai.production.staticQualificationPrepared");
        return view;
    }
}
