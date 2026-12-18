using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

// A single synchronous production query owns these scalar lookup values.
// A different construction object (including a projected copy) falls back.
internal sealed class RecruitmentConstructionIndex
{
    private readonly ModConstructionRules source;
    private readonly Dictionary<string, (string Kind, string Offer, int Level)[]> profiles;
    internal RecruitmentConstructionIndex(ModConstructionRules source)
    {
        this.source = source;
        profiles = source.Buildings.SelectMany(b => b.Value.Recruitment.Select(r => (Kind: b.Key, Offer: r)))
            .Concat((source.Recruitment ?? Array.Empty<ModBuildingRecruit>())
                .SelectMany(r => r.BuildingKinds!.Select(kind => (Kind: kind, Offer: r))))
            .GroupBy(p => p.Offer.Profile, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(p => (p.Kind, p.Offer.Id, p.Offer.MinimumLevel)).ToArray(), StringComparer.Ordinal);
    }
    private RecruitmentConstructionIndex(ModConstructionRules copy, RecruitmentConstructionIndex origin)
    { source = copy; profiles = origin.profiles; }
    internal RecruitmentConstructionIndex ForCopy(ModConstructionRules copy) => new(copy, this);
    internal bool TryAllowed(ModConstructionRules rules, string profile, string offer, CellState site, out bool allowed)
    {
        allowed = false;
        if (!ReferenceEquals(source, rules)) return false;
        allowed = !profiles.TryGetValue(profile, out var entries)
            || entries.Any(e => e.Kind == site.BuildingKind && e.Offer == offer && site.BuildingLevel >= e.Level);
        return true;
    }
}
