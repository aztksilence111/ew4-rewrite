using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public sealed record CommanderBattleRecord(long DefeatedTroops = 0, int MaximumDamage = 0);

public sealed record CommanderRecord(long DefeatedTroops = 0, int MaximumDamage = 0,
    long StagesCleared = 0, long ConquestsCleared = 0);

public static class CommanderRecords
{
    internal static WorldState Observe(WorldState world, UnitState source, int damage = 0, bool defeatedTroop = false)
    {
        if (world.OrderProbe || world.LocalMultiplayer != null || source.CommanderId is not { } id
            || !world.Factions.Any(faction => faction.Id == source.Owner && faction.Human)) return world;

        var prior = world.CommanderBattleRecords.GetValueOrDefault(id);
        if (prior != null && damage <= prior.MaximumDamage && !defeatedTroop) return world;
        var records = new Dictionary<string, CommanderBattleRecord>(world.CommanderBattleRecords, StringComparer.Ordinal);
        records[id] = new(checked((prior?.DefeatedTroops ?? 0) + (defeatedTroop ? 1 : 0)),
            Math.Max(prior?.MaximumDamage ?? 0, damage));
        return world with { CommanderBattleRecords = records };
    }

    internal static IReadOnlyDictionary<string, CommanderRecord> Settle(GameSession session, int mode,
        IReadOnlyDictionary<string, string>? scenarioDefinitions)
    {
        var stored = session.Account.CommanderRecords;
        var world = session.World;
        if (mode is not (1 or 2) || world.LocalMultiplayer != null) return stored;

        var participating = world.CommanderBattleRecords.Keys.ToHashSet(StringComparer.Ordinal);
        participating.UnionWith(world.Units.Where(unit => unit.Owner == session.PlayerFaction && unit.CommanderId != null)
            .Select(unit => unit.CommanderId!));
        var roster = session.Account.Roster.ToDictionary(commander => commander.Id, commander => commander.DefinitionId);
        var records = new Dictionary<string, CommanderRecord>(stored, StringComparer.Ordinal);
        foreach (var group in world.Commanders.Where(commander => commander.Owner == session.PlayerFaction && participating.Contains(commander.Id))
            .Select(commander => (commander.Id, Definition: roster.GetValueOrDefault(commander.Id) ?? commander.DefinitionId
                ?? scenarioDefinitions?.GetValueOrDefault(commander.Id)))
            .Where(commander => commander.Definition != null).GroupBy(commander => commander.Definition!))
        {
            var battle = group.Select(commander => world.CommanderBattleRecords.GetValueOrDefault(commander.Id) ?? new()).ToArray();
            var prior = stored.GetValueOrDefault(group.Key) ?? new();
            bool won = world.Outcome == BattleOutcome.Victory;
            records[group.Key] = new(checked(prior.DefeatedTroops + battle.Sum(entry => entry.DefeatedTroops)),
                Math.Max(prior.MaximumDamage, battle.Max(entry => entry.MaximumDamage)),
                checked(prior.StagesCleared + (won && mode == 1 ? 1 : 0)),
                checked(prior.ConquestsCleared + (won && mode == 2 ? 1 : 0)));
        }
        return records;
    }
}
