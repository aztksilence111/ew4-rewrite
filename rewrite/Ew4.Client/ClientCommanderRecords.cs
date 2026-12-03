using Ew4.Core;
using Ew4.Legacy;

namespace Ew4.Client;

public sealed partial class ClientGame
{
    private object CommanderRecordsView()
    {
        var account = Account();
        var owned = account.Roster.Select(commander => commander.DefinitionId).ToHashSet(StringComparer.Ordinal);
        var sources = content.Catalogs.Runtime.SourceTrees.GetProperty("def_commander.xml").GetProperty("children");
        var entries = sources.EnumerateArray().Select(entry => entry.GetProperty("attributes"))
            .Select(attributes =>
            {
                var id = "ew4.commander." + attributes.GetProperty("id").GetString();
                var name = attributes.GetProperty("name").GetString()!;
                string image = attributes.TryGetProperty("image", out var value) ? value.GetString()! : name + ".png";
                return new { id, name = content.Label(name), image, stats = account.CommanderRecords.GetValueOrDefault(id) };
            }).GroupBy(entry => entry.name, StringComparer.Ordinal)
            .Where(group => group.Any(entry => entry.stats != null || owned.Contains(entry.id)))
            .Select(group =>
            {
                // Scenario copies keep their definition IDs in saves, but share one career card.
                var representative = group.FirstOrDefault(entry => owned.Contains(entry.id)) ?? group.First();
                var records = group.Where(entry => entry.stats != null).Select(entry => entry.stats!).ToArray();
                var stats = new CommanderRecord(records.Sum(record => record.DefeatedTroops),
                    records.Select(record => record.MaximumDamage).DefaultIfEmpty().Max(),
                    records.Sum(record => record.StagesCleared), records.Sum(record => record.ConquestsCleared));
                return new { representative.id, representative.name, representative.image, stats };
            }).ToArray();
        return new { entries };
    }

    private IReadOnlyDictionary<string, string> CommanderRecordScenarioDefinitions(string scenario, LegacyBattle source)
    {
        var definitions = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int index = 0; index < source.Armies.Count; index++)
            if (content.Catalogs.Runtime.Commanders.TryGetValue(source.Armies[index].Commander, out var commander))
                definitions.Add(scenario + ".unit." + index + ".commander", commander.Definition.Id);
        foreach (var (candidate, index) in source.Taverns.SelectMany(tavern => tavern.Candidates).Select((candidate, index) => (candidate, index)))
            definitions.Add(scenario + ".tavern." + index + ".commander", content.Catalogs.Runtime.Commanders[candidate.CommanderId].Definition.Id);
        return definitions;
    }
}
