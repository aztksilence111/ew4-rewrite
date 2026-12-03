using System.Text.Json.Serialization;
using Ew4.Core;

namespace Ew4.Client;

// Keep stockpiles exact when the browser reads or sends 64-bit quantities.
[JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
public sealed record ClientAidAmounts(long Money, long Industry, long Food)
{
    internal static ClientAidAmounts? From(Resources? value) => value == null ? null : new(value.Money, value.Industry, value.Food);
    internal Resources ToResources() => new(Money, Industry, Food);
}

public sealed partial class ClientGame
{
    private bool ConquestDiplomacy() => content.Scenarios.Single(s => s.Id == Require().Session.World.ScenarioId).Mode == 2;

    private object DiplomacyView(ClientCommand command)
    {
        var current = Require();
        if (!ConquestDiplomacy()) throw new RuleViolation("diplomacy.mode", "外交仅在征服模式开放");
        var player = current.Session.World.Factions.Single(f => f.Id == current.Session.PlayerFaction);
        return new { current.Session.Revision, player = current.Session.PlayerFaction, presentation = content.Diplomacy.Presentation,
            playerCapital = player.Capital, playerCapitalName = player.Capital is { } ownCapital ? current.Session.World.Cells[ownCapital.Cell].Name ?? (ownCapital.Cell + 1).ToString() : null,
            factions = current.Session.World.Factions.Where(f => f.Id != current.Session.PlayerFaction)
                .Select(f => new { f.Id, quote = DemandDiplomacy.Quote(current.Session.World, current.Session.PlayerFaction, f.Id),
                    purchase = PaidSurrender.Quote(current.Session.World, current.Session.PlayerFaction, f.Id,
                        current.Rules.Recruitment.GetValueOrDefault(f.Id)?.Values ?? Enumerable.Empty<RecruitmentOffer>()),
                    aid = ClientAidAmounts.From(WorldDiplomacy.AidLimit(current.Session.World, current.Session.PlayerFaction, f.Id)),
                    capital = f.Capital, capitalName = f.Capital is { } capital ? current.Session.World.Cells[capital.Cell].Name ?? (capital.Cell + 1).ToString() : null }).ToArray() };
    }

    private object DiplomacyAction(ClientCommand command)
    {
        if (!ConquestDiplomacy()) throw new RuleViolation("diplomacy.mode", "外交仅在征服模式开放");
        var current = Require();
        var world = current.Session.World;
        string player = current.Session.PlayerFaction;
        var change = command.Op switch
        {
            "declare_war" => DemandDiplomacy.DeclareWar(world, world.Revision, player, command.Target!),
            "purchase_surrender" => PaidSurrender.Demand(world, world.Revision, player, command.Target!,
                current.Rules.Recruitment.GetValueOrDefault(command.Target!)?.Values ?? Enumerable.Empty<RecruitmentOffer>()),
            "send_aid" => WorldDiplomacy.SendAid(world, world.Revision, player, command.Target, command.Aid?.ToResources()),
            _ => DemandDiplomacy.Demand(world, world.Revision, player, command.Target!)
        };
        Commit(change, autoSave: false);
        movementHistory.Reset(game!.Session.World);
        AutoSave();
        return View();
    }
}
