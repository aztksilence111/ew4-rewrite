using System.Security.Cryptography;
using System.Text;
using Ew4.Core;

namespace Ew4.Client;

public sealed partial class ClientGame
{
    private object? StageIntro(string scenario)
    {
        var presentation = content.Presentations.Values.FirstOrDefault(p => p.Id == scenario || p.Alternate == scenario);
        if (presentation == null || content.Scenarios.Single(s => s.Id == scenario).Mode != 1) return null;
        var source = RequestBattle(scenario);
        var screen = content.Extensions.StageIntroPresentations.GetValueOrDefault(scenario) ?? content.Extensions.StageIntroPresentations.GetValueOrDefault("*");
        var rules = Require().Session.World.ScenarioVictory ?? Require().Rules.Turns.Victory.Custom;
        return new { title = content.Label(screen?.Title ?? content.Scenarios.Single(s => s.Id == scenario).Name),
            description = content.Label(screen?.Description ?? presentation.Description), commander = screen?.Commander ?? presentation.Commander,
            objectives = content.Label(screen?.Objectives ?? rules?.DescriptionKey ?? ""),
            minimumRatingRound = source.Header[12], highestRatingRound = source.Header[13], presentation = screen };
    }
    private GameSession SettleBattle(GameSession session, WorldState? previous = null, WorldTurnRules? turnRules = null)
    {
        if (session.World.Story != null)
        {
            session = session with { World = StoryPlayback.BindEnding(session.World) };
            if (session.World.Outcome != BattleOutcome.Continue && StoryPlayback.BlocksSettlement(session.World)) return session;
        }
        if (string.IsNullOrEmpty(session.BattleId))
        {
            // Old saves have no run identity. One conservative migration identity per scenario/player
            // prevents replaying different pre-migration snapshots for repeated conquest rewards.
            string key = session.ContentRevision + ":" + session.World.ScenarioId + ":" + session.PlayerFaction;
            session = session with { BattleId = "legacy-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key))) };
        }
        int mode = content.Scenarios.Single(s => s.Id == session.World.ScenarioId).Mode;
        if (session.World.LocalMultiplayer is { } local)
        {
            string? winningCountry = mode == 2 && local.WinnerFaction is string winner && local.HumanFactions.Contains(winner)
                ? FactionCountries(session.World).GetValueOrDefault(winner) : null;
            return BattleSettlement.Settle(session, 4, "", 1, 0, winningCountry);
        }
        var presentation = content.Presentations.Values.FirstOrDefault(p => p.Id == session.World.ScenarioId || p.Alternate == session.World.ScenarioId);
        var source = RequestBattle(session.World.ScenarioId);
        var campaignAccount = CampaignProgress.Settle(content, session);
        if (!ReferenceEquals(campaignAccount, session.Account)) session = session with { Account = campaignAccount };
        var turns = turnRules ?? Require().Rules.Turns;
        int? victoryStars = mode == 1 && session.World.Outcome == BattleOutcome.Victory
            ? ExtensionVictory.RatingStars(session.World, session.World.Factions.Single(f => f.Id == session.PlayerFaction).Camp,
                turns.NeutralCamps, session.World.ScenarioVictory ?? turns.Victory.Custom, turns.Victory.Scripts) : null;
        var definitions = session.World.Phase == TurnPhase.Finished && (mode is 1 or 2)
            && !session.Account.BattleResults.ContainsKey(session.BattleId)
            ? CommanderRecordScenarioDefinitions(session.World.ScenarioId, source) : null;
        session = BattleSettlement.Settle(session, mode, presentation?.Id ?? session.World.ScenarioId, source.Header[12], source.Header[13],
            mode == 2 ? FactionCountries(session.World).GetValueOrDefault(session.PlayerFaction) : null, victoryStars,
            content.Extensions.Metagame.BattleRewards, definitions);
        if (content.Extensions.Metagame.Objectives.Count == 0) return session;
        var account = MetagameObjectives.Observe(session.Account, content.Extensions.Metagame.Objectives, ObjectiveContext(session, previous));
        return ReferenceEquals(account, session.Account) ? session : session with { Account = account };
    }

    private IReadOnlyDictionary<string, string[]> ConquestVictoryFlags(bool localMultiplayer)
    {
        var account = Account();
        var victories = account.ConquestVictories.Where(victory => victory.LocalMultiplayer == localMultiplayer);
        if (!localMultiplayer)
            victories = victories.Concat(account.BattleResults.Values
                .Where(result => result.Outcome == "Victory" && result.Country != null)
                .Select(result => new ConquestVictory(result.Scenario, result.Country!, false)));
        var scenarios = content.Scenarios.Where(scenario => scenario.Mode == 2).Select(scenario => scenario.Id).ToHashSet(StringComparer.Ordinal);
        return victories.Where(victory => scenarios.Contains(victory.Scenario))
            .GroupBy(victory => victory.Scenario, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(victory => content.Countries.Canonical(victory.Country))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);
    }

    private object? BattleResultView(GameSession session)
    {
        var result = session.BattleResult;
        if (result == null) return null;
        string scenario = session.World.ScenarioId;
        var entry = content.Presentations.Values.FirstOrDefault(p => p.Id == scenario || p.Alternate == scenario);
        var next = session.World.LocalMultiplayer != null || entry == null || entry.Chapter == 0 ? null : content.Presentations.Values
            .Where(p => p.Chapter == entry.Chapter && string.CompareOrdinal(p.Id, entry.Id) > 0
                && CampaignProgress.Accessible(content, session.Account, p.Id)
                && (p.Countries.Length == 0 || p.Countries.Select(content.Countries.Canonical).Contains(content.Countries.Canonical(content.Battle(scenario).Factions.Single(f => !f.Ai).CountryId))))
            .OrderBy(p => p.Id, StringComparer.Ordinal).FirstOrDefault();
        var ids = session.RosterDeployments.Where(q => q.Faction == session.PlayerFaction).SelectMany(q => q.CommanderIds).ToHashSet();
        var generals = session.Account.Roster.Where(c => ids.Contains(c.Id)).Select(c => {
            var definition = content.Catalogs.Accounts.Rules().Definitions[c.DefinitionId];
            var runtime = session.World.Commanders.FirstOrDefault(g => g.Id == c.Id);
            return new { c.Id, name = content.Label(definition.DisplayName), image = definition.DisplayName + ".png",
                rank = runtime?.Rank.Level ?? c.Learning.Rank.Level, title = runtime?.Title.Level ?? c.Learning.Title.Level,
                withdrawn = runtime?.Withdrawn ?? false };
        }).ToArray();
        var victory = Require().Rules.Turns.Victory;
        var custom = session.World.ScenarioVictory ?? victory.Custom;
        int? roundLimit = custom == null ? victory.RoundLimit : custom.RoundLimit;
        bool customEnding = session.World.Story?.Runs.Any(r => r.Kind == "ending" && r.Completed && r.Result != "cancelled") == true;
        string? failureDescriptionKey = !customEnding && session.World.LocalMultiplayer == null && result.Outcome == "Defeat"
            ? roundLimit.HasValue && session.World.Round > roundLimit.Value ? "desc_failure 2" : "desc_failure 1" : null;
        return new { result.Id, result.Scenario, result.Outcome, result.Round, result.Stars,
            result.MinimumRatingRound, result.HighestRatingRound, result.AwardMedals, result.CollectedMedals,
            name = content.Scenarios.Single(s => s.Id == scenario).Name, nextScenario = next?.Id, generals,
            failureDescriptionKey, failureDescription = failureDescriptionKey == null ? null : content.Label(failureDescriptionKey),
            failureSpeaker = failureDescriptionKey == null || entry?.Commander == null ? null
                : new { portrait = entry.Commander + ".png", name = content.Label("name_" + entry.Commander) },
            localMultiplayer = LocalMultiplayerView(session),
            presentation = content.Extensions.VictoryPresentations.TryGetValue(scenario, out var screen) ? screen
                : content.Extensions.VictoryPresentations.GetValueOrDefault("*") };
    }
}
