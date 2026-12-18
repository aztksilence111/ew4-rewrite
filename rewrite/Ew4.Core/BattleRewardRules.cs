using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public readonly record struct BattleCurrencyReward(long Medals = 0, long Badges = 0);

public sealed record ConquestRewardBand(int MinimumScore, long Medals = 0, long Badges = 0);

public sealed record ConquestRewardPolicy(ConquestRewardBand[]? Bands = null, bool RewardOnDefeat = true);

public sealed record BattleRewardRules
{
    public IReadOnlyDictionary<string, BattleCurrencyReward[]> Campaign { get; init; } = new Dictionary<string, BattleCurrencyReward[]>();
    public IReadOnlyDictionary<string, ConquestRewardPolicy> Conquest { get; init; } = new Dictionary<string, ConquestRewardPolicy>();

    public void Validate()
    {
        if (Campaign == null || Conquest == null) Invalid("Campaign and conquest reward tables must be objects");
        foreach (var (scenario, stars) in Campaign)
        {
            if (string.IsNullOrWhiteSpace(scenario) || stars == null || stars.Length != 5
                || stars.Any(reward => reward.Medals < 0 || reward.Badges < 0))
                Invalid("Expected five nonnegative campaign rewards for " + scenario);
            for (int i = 1; i < stars.Length; i++)
                if (stars[i].Medals < stars[i - 1].Medals || stars[i].Badges < stars[i - 1].Badges)
                    Invalid("Campaign rewards must increase or stay equal with rating for " + scenario);
        }
        foreach (var (scenario, policy) in Conquest)
        {
            if (string.IsNullOrWhiteSpace(scenario) || policy == null) Invalid("Invalid conquest reward policy for " + scenario);
            if (policy.Bands is not { } bands) continue;
            int previous = 101;
            foreach (var band in bands)
            {
                if (band == null || band.MinimumScore < 1 || band.MinimumScore >= previous || band.Medals < 0 || band.Badges < 0)
                    Invalid("Expected strictly descending conquest thresholds from 1 to 100 and nonnegative rewards for " + scenario);
                previous = band.MinimumScore;
            }
        }
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void Invalid(string message) => throw new RuleViolation("metagame.battle_rewards", message);
}
