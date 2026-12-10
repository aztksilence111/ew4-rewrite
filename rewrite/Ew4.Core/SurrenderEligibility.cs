using System;
using System.Linq;

namespace Ew4.Core;

// Optional scenario policy. Default diplomacy retains its existing behavior.
public sealed record SurrenderEligibility
{
    public int MinimumRound { get; init; }
    public int MaximumRemainingBuildingPercent { get; init; } = 100;
    public int MinimumOccupiedBuildings { get; init; }
    public int MaximumTargetUnits { get; init; } = int.MaxValue;
    public int MinimumUnitRatio { get; init; } = 1;
    public bool RequirePayment { get; init; }
    public void Validate()
    {
        if (MinimumRound < 0 || MaximumRemainingBuildingPercent is < 0 or > 100 || MinimumOccupiedBuildings < 0
            || MaximumTargetUnits < 0 || MinimumUnitRatio is < 1 or > 100)
            throw new RuleViolation("diplomacy.eligibility", "Invalid surrender eligibility");
    }
    public string? Block(WorldState world, string actor, string target, int initial, int remaining, int occupied)
    {
        if (world.Round < MinimumRound) return "surrender_round";
        if (initial == 0 || (long)remaining * 100 > (long)initial * MaximumRemainingBuildingPercent) return "surrender_territory";
        if (occupied < MinimumOccupiedBuildings) return "surrender_occupation";
        int targetUnits = world.Units.Count(u => u.Owner == target);
        if (targetUnits > MaximumTargetUnits) return "surrender_units";
        if (world.Units.Count(u => u.Owner == actor) < (long)Math.Max(1, targetUnits) * MinimumUnitRatio) return "surrender_advantage";
        return null;
    }
}
