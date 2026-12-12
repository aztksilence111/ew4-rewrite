using Ew4.Core;
using Ew4.Persistence;

internal static class EnemyInstallationChecks
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) throw new InvalidOperationException(label); }
        void Reject(Action action, string code)
        {
            try { action(); } catch (RuleViolation e) { Check(e.Code == code, code + ": " + e.Code); return; }
            throw new InvalidOperationException("Expected " + code);
        }
        var fixture = WorldChecks.Example();
        var actor = fixture.Units[1] with { Cell = 4, RemainingMovement = 6 };
        var target = fixture.Units[0] with { Cell = 1 };
        var world = fixture with { Units = [actor, target],
            Factions = fixture.Factions.Select(f => f with { Resources = new(1000, 1000, 1000) }).ToArray() };
        var rules = new InstallationBuildRules { Kind = "trench", Purchase = new() { Cost = new(30, 10, 0), AllowSea = false } };
        var transport = new TransportPurchaseRules();
        foreach (var state in new[] { world, WorldDiplomacy.Set(world, "winner", "loser", "hostile") })
        {
            byte[] before = WorldSave.Encode(state);
            Check(WorldSupportActions.CanBuildInstallation(state, actor.Id, rules), "enemy land offers fieldworks");
            Check(WorldSupportActions.InstallationCost(state, actor.Id, rules) == rules.Purchase.Cost, "enemy fieldwork quote");
            Check(!WorldSupportActions.CanBuyTransport(state, actor.Id, transport), "enemy land excludes transport");
            Reject(() => WorldSupportActions.BuyTransport(state, state.Revision, actor.Id, transport), "purchase.site");
            var built = WorldSupportActions.BuildInstallation(state, state.Revision, actor.Id, rules).State;
            Check(built.Cells[actor.Cell].InstallationKind == "trench" && built.Cells[actor.Cell].Owner == "loser", "build without land capture");
            Check(built.Factions.Single(f => f.Id == "winner").Resources == new Resources(970, 990, 1000)
                && built.Factions.Single(f => f.Id == "loser").Resources == new Resources(1000, 1000, 1000), "builder pays fieldwork cost");
            Check(built.Units.Single(u => u.Id == actor.Id).Acted && built.Units.Single(u => u.Id == actor.Id).RemainingMovement == 0, "fieldworks exhaust action");
            Reject(() => WorldActions.Move(built, built.Revision, actor.Id, 5), "move.unit");
            Reject(() => WorldBattle.Attack(built, built.Revision, actor.Id, target.Id, new()), "attack.unavailable");
            var restored = WorldSave.Decode(WorldSave.Encode(built), built.ContentRevision);
            Check(restored.Units.Single(u => u.Id == actor.Id).Acted && restored.Units.Single(u => u.Id == actor.Id).RemainingMovement == 0
                && restored.Cells[actor.Cell].InstallationKind == "trench", "fieldworks and action survive save/load");
            Check(before.SequenceEqual(WorldSave.Encode(state)) && built.RandomState == state.RandomState && built.AiRandomState == state.AiRandomState,
                "fieldwork input and random streams preserved");
        }
        foreach (var spent in new[] { actor with { Acted = true }, actor with { Acted = true, RemainingMovement = 0 } })
        {
            var state = world with { Units = [spent, target] };
            Check(!WorldSupportActions.CanBuildInstallation(state, actor.Id, rules), "spent unit cannot build on enemy land");
            Reject(() => WorldSupportActions.BuildInstallation(state, state.Revision, actor.Id, rules), "installation.unavailable");
        }
        var poor = world with { Factions = world.Factions.Select(f => f.Id == "winner" ? f with { Resources = new(29, 10, 0) } : f).ToArray() };
        Check(!WorldSupportActions.CanBuildInstallation(poor, actor.Id, rules), "enemy construction requires funds");
        Reject(() => WorldSupportActions.BuildInstallation(poor, poor.Revision, actor.Id, rules), "purchase.resources");
        return checks;
    }
}
