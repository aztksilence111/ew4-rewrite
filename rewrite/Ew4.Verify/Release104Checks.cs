using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ew4.Client;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Persistence;

internal static class Release104Checks
{
    internal static int Run(string root)
    {
        int checks = 0;
        var directory = Path.Combine(root, "rewrite/data");
        byte[] Read(string p) => File.ReadAllBytes(p.StartsWith("data/", StringComparison.Ordinal)
            ? Path.Combine(directory, "legacy", p[5..]) : Path.Combine(directory, p));
        void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
        void Reject(Action action, string code)
        {
            try { action(); } catch (RuleViolation e) { Check(e.Code == code, label: code); return; }
            throw new Exception("Expected " + code);
        }
        var world = WorldChecks.Example() with { Round = 20 };
        var policy = new SurrenderEligibility { MinimumRound = 20, MaximumRemainingBuildingPercent = 30,
            MinimumOccupiedBuildings = 2, MaximumTargetUnits = 1, MinimumUnitRatio = 1, RequirePayment = true };
        Check(policy.Block(world, "winner", "loser", 10, 3, 2) == null, "inclusive policy thresholds");
        Check(policy.Block(world with { Round = 19 }, "winner", "loser", 10, 3, 2) == "surrender_round", "minimum round");
        Check(policy.Block(world, "winner", "loser", 10, 4, 2) == "surrender_territory", "remaining territory");
        Check(policy.Block(world, "winner", "loser", 10, 3, 1) == "surrender_occupation", "occupation threshold");
        Check((policy with { MaximumTargetUnits = 0 }).Block(world, "winner", "loser", 10, 3, 2) == "surrender_units", "unit ceiling");
        Check((policy with { MinimumUnitRatio = 2 }).Block(world, "winner", "loser", 10, 3, 2) == "surrender_advantage", "unit ratio");
        Reject(() => (policy with { MinimumUnitRatio = 0 }).Validate(), "diplomacy.eligibility");
        var configBytes = JsonNode.Parse(File.ReadAllBytes(Path.Combine(root, "rewrite/data/rewrite/diplomacy.json")))!.AsObject();
        configBytes["scenarioEligibility"] = JsonNode.Parse("""
            {"*":{"minimumRound":5},"conquest1":{"minimumRound":20,"requirePayment":true}}
            """);
        var config = DiplomacyConfiguration.Read(p => p == "rewrite/diplomacy.json"
            ? Encoding.UTF8.GetBytes(configBytes.ToJsonString()) : Read(p));
        Check(config.ResolveRules("conquest1", new Dictionary<string,string>(), "winner").Eligibility is { MinimumRound:20, RequirePayment:true }, "scenario takes precedence");
        Check(config.ResolveRules("conquest2", new Dictionary<string,string>(), "winner").Eligibility?.MinimumRound == 5, "wildcard policy");
        var paid = world with { Cells = world.Cells.Select((c,i) => i == 0 ? c with { BuildingKind = "city", BuildingLevel = 1 } : c).ToArray(),
            Factions = world.Factions.Select(f => f.Id == "winner" ? f with { Resources = new(10000,10000,10000) } : f).ToArray(),
            Demands = new() { Rules = new() { Pressure = null, Eligibility = new() { MinimumRound = 20, RequirePayment = true } } } };
        paid = DemandDiplomacy.Initialize(paid);
        Check(DemandDiplomacy.Quote(paid, "winner", "loser").DemandBlocked == "occupation", "existing random surrender occupation gate");
        var offer = new RecruitmentOffer { Id = "fixture", Template = paid.Units[0].Combatant, Cost = new(100,100,0) };
        Check(PaidSurrender.Quote(paid, "winner", "loser", [offer]).Blocked == null, "payment can replace occupation gate when policy allows");
        Check(PaidSurrender.Quote(paid with { Round = 19 }, "winner", "loser", [offer]).Blocked == "surrender_round", "payment cannot bypass scenario gate");
        var result = PaidSurrender.Demand(paid, paid.Revision, "winner", "loser", [offer]).State;
        Check(result.Factions.Single(f=>f.Id=="loser").Defeated && result.Cells.All(c=>c.Owner=="winner"), "paid outcome transfers land");
        Check(WorldSave.Decode(WorldSave.Encode(paid), "fixture.1").Demands?.Rules.Eligibility?.RequirePayment == true, "policy survives save");

        var baseline = new ClientContent(Read, ["conquest1"]);
        using var preview = JsonDocument.Parse(JsonSerializer.Serialize(baseline.ConquestPreview("conquest1"), ClientGame.Json));
        var factions = preview.RootElement.GetProperty("factions").EnumerateArray().ToArray();
        var allowed = factions.Where(f=>f.GetProperty("playable").GetBoolean()).Select(f=>f.GetProperty("id").GetString()!).ToArray();
        Check(allowed.Length > 1, "baseline retains multiple playable countries");
        var cells = preview.RootElement.GetProperty("cells");
        foreach (var f in factions)
            if (f.GetProperty("center").ValueKind == JsonValueKind.Number)
                Check(cells[f.GetProperty("center").GetInt32()].GetProperty("owner").GetString() == f.GetProperty("id").GetString(), "flag center on actual territory");
        var allowlist = JsonSerializer.SerializeToUtf8Bytes(new { schema=1, scenarios=new Dictionary<string,string[]> { ["conquest1"]=[allowed[0]] } });
        var restricted = new ClientContent(p=>p=="rewrite/conquest-selection.json" ? allowlist : Read(p), ["conquest1"]);
        using var narrowed = JsonDocument.Parse(JsonSerializer.Serialize(restricted.ConquestPreview("conquest1"), ClientGame.Json));
        Check(narrowed.RootElement.GetProperty("factions").EnumerateArray().Count(f=>f.GetProperty("playable").GetBoolean()) == 1, "allowlist filters preview");
        var game = new ClientGame(restricted, Path.Combine(root, "build/release-1.0.4-20261210/qa/client"));
        using var denied = JsonDocument.Parse(game.Dispatch("/api/start", JsonSerializer.Serialize(new { scenario="conquest1", country=allowed[1] })));
        Check(!denied.RootElement.GetProperty("ok").GetBoolean() && denied.RootElement.GetProperty("code").GetString()=="preview.selection", "public API rejects excluded country");
        using var localChoices = JsonDocument.Parse(game.Dispatch("/api/local-players", JsonSerializer.Serialize(new { scenario="conquest1", country=allowed[0] })));
        Check(localChoices.RootElement.GetProperty("ok").GetBoolean() && localChoices.RootElement.GetProperty("data").GetArrayLength()==1, "local multiplayer list respects allowlist");
        var started = restricted.Start("conquest1", allowed[0], null, null, null, 100, 200);
        Check(started.Session.World.Factions.Count(f=>f.Human) == 1 && started.Session.World.Units.Count > 0, "allowed start succeeds");
        Reject(()=>new ClientContent(p=>p=="rewrite/conquest-selection.json" ? Encoding.UTF8.GetBytes("{\"schema\":1,\"scenarios\":{\"conquest1\":[]}}") : Read(p), ["conquest1"]), "preview.selection");
        return checks;
    }
}
