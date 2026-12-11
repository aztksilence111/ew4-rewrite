using Ew4.Core;

namespace Ew4.Client;

public static class CampaignRecruitmentMigration
{
    public static GameSession Refresh(GameSession state, GameSession savedBaseline, GameSession currentBaseline)
    {
        var savedFaction = savedBaseline.World.Factions.Single(f => f.Id == savedBaseline.PlayerFaction);
        var currentFaction = currentBaseline.World.Factions.Single(f => f.Id == currentBaseline.PlayerFaction);
        var actualFaction = state.World.Factions.Single(f => f.Id == savedBaseline.PlayerFaction);
        var recruitment = actualFaction.Recruitment.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        foreach (string id in savedFaction.Recruitment.Keys.Union(currentFaction.Recruitment.Keys, StringComparer.Ordinal))
        {
            bool had = savedFaction.Recruitment.TryGetValue(id, out var before);
            bool has = currentFaction.Recruitment.TryGetValue(id, out var after);
            if (had == has && Equals(before, after)) continue;
            bool matchesSavedBaseline = recruitment.TryGetValue(id, out var actual) ? had && Equals(actual, before) : !had;
            if (!matchesSavedBaseline) continue;
            if (has) recruitment[id] = after!;
            else recruitment.Remove(id);
        }
        var updated = actualFaction with { Recruitment = recruitment,
            IncomeBonus = actualFaction.IncomeBonus == savedFaction.IncomeBonus ? currentFaction.IncomeBonus : actualFaction.IncomeBonus };
        return state with { World = state.World with { Factions = state.World.Factions.Select(f => f.Id == updated.Id ? updated : f).ToArray() } };
    }
}
