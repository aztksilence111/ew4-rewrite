using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Persistence;

internal static class FeedbackDecember11Checks
{
    public static int Run(string root)
    {
        int checks = 0;
        void Check(bool value, string label) { checks++; if (!value) throw new InvalidOperationException("December feedback: " + label); }
        byte[] Read(string path) => File.ReadAllBytes(Path.Combine(root, "rewrite/data", path.StartsWith("data/") ? "legacy/" + path[5..] : path));
        var content = new ClientContent(Read, Directory.GetFiles(Path.Combine(root, "rewrite/data/original"), "*.btl"));
        string folder = Path.Combine(root, "build/r-feedback-20261211/qa/profile");
        Directory.CreateDirectory(folder);
        var donor = content.Catalogs.Accounts.FromDefinition(1, "feedback.donor");
        var receiver = content.Catalogs.Accounts.FromDefinition(2, "feedback.receiver");
        var account = new PlayerAccount { Id = "local", ContentRevision = content.Catalogs.Accounts.SourceRevision,
            Medals = 10000, TechnologyStars = 999, Roster = [donor, receiver] };
        string profilePath = Path.Combine(folder, "account.json");
        File.WriteAllBytes(profilePath, JsonSerializer.SerializeToUtf8Bytes(account, ClientGame.Json));
        var host = new ClientGame(content, folder);
        JsonElement Call(string route, object args)
        {
            using var result = JsonDocument.Parse(host.Dispatch("/api/" + route, JsonSerializer.Serialize(args, ClientGame.Json)));
            Check(result.RootElement.GetProperty("ok").GetBoolean(), route + ": " + result.RootElement);
            return result.RootElement.GetProperty("data").Clone();
        }
        var view = Call("start", new { scenario = "conquest1", country = "fra" });
        string unitId = view.GetProperty("units").EnumerateArray().First(u => u.GetProperty("owner").GetString() == view.GetProperty("playerFaction").GetString()
            && u.GetProperty("commanderId").ValueKind == JsonValueKind.Null).GetProperty("id").GetString()!;
        view = Call("action", new { op = "deploy", unit = unitId, commander = donor.Id, revision = view.GetProperty("revision").GetInt64() });
        Call("save", new { mode = 2, slot = 1 });
        var deployedView = view.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("id").GetString() == unitId).Clone();
        var storedAccount = JsonSerializer.Deserialize<PlayerAccount>(File.ReadAllBytes(profilePath), ClientGame.Json)!;
        var regrouped = AccountCommanders.Inherit(storedAccount, storedAccount.Revision, donor.Id, receiver.Id, [], content.Catalogs.Accounts.Rules());
        File.WriteAllBytes(profilePath, JsonSerializer.SerializeToUtf8Bytes(regrouped, ClientGame.Json));
        host = new(content, folder);
        view = Call("load", new { mode = 2, slot = 1 });
        var detached = view.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("id").GetString() == unitId);
        Check(detached.GetProperty("commanderId").ValueKind == JsonValueKind.Null, "regrouped deployed commander vanishes on real client load");
        Check(detached.GetProperty("cell").GetInt32() == deployedView.GetProperty("cell").GetInt32(), "commander removal keeps the army in place");
        var deployment = Call("deployment", new { unit = unitId, revision = view.GetProperty("revision").GetInt64() });
        Check(deployment.GetProperty("used").GetInt32() == 1, "loading does not refund deployment quota");
        Call("save", new { mode = 2, slot = 2 });
        host = new(content, folder); view = Call("load", new { mode = 2, slot = 2 });
        Check(view.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("id").GetString() == unitId)
            .GetProperty("commanderId").ValueKind == JsonValueKind.Null, "second save and restart preserve commander removal");

        Call("start", new { scenario = "campaign1_01" }); Call("save", new { mode = 1, slot = 1 });
        var technology = Call("technology", new { group = 0 });
        int lockedSlot = technology.GetProperty("entries").EnumerateArray().First(e => e.GetProperty("level").GetInt32() < 0).GetProperty("slot").GetInt32();
        Call("technology", new { op = "upgrade", group = 0, slot = lockedSlot, revision = technology.GetProperty("revision").GetInt64() });
        Call("save", new { mode = 1, slot = 3 });
        host = new(content, folder); Call("load", new { mode = 1, slot = 3 });
        Call("save", new { mode = 1, slot = 4 });
        var equalRevisionSlot = JsonSerializer.Deserialize<ClientSlot>(File.ReadAllBytes(Path.Combine(folder, "saves/mode-1/slot-4.json")), ClientGame.Json)!;
        Check(equalRevisionSlot.TechnologySnapshot![lockedSlot] == 0, "technology refresh also applies when the saved account already has the current revision");
        host = new(content, folder); Call("load", new { mode = 1, slot = 1 });
        Call("save", new { mode = 1, slot = 2 });
        var slot = JsonSerializer.Deserialize<ClientSlot>(File.ReadAllBytes(Path.Combine(folder, "saves/mode-1/slot-2.json")), ClientGame.Json)!;
        var baseline = content.Start("campaign1_01", null, account);
        using var doc = JsonDocument.Parse(slot.Session);
        var payload = doc.RootElement.GetProperty("payload");
        var session = SessionSave.Decode(slot.Session, new(payload.GetProperty("contentRevision").GetString()!,
            payload.GetProperty("world").GetProperty("payload").GetProperty("contentRevision").GetString()!, payload.GetProperty("account").GetProperty("contentRevision").GetString()!));
        var current = content.Start("campaign1_01", null, session.Account);
        var oldPlayer = baseline.Session.World.Factions.Single(f => f.Id == baseline.Session.PlayerFaction);
        var newPlayer = current.Session.World.Factions.Single(f => f.Id == current.Session.PlayerFaction);
        var actualPlayer = session.World.Factions.Single(f => f.Id == session.PlayerFaction);
        Check(newPlayer.Recruitment.Keys.Except(oldPlayer.Recruitment.Keys).Any(), "the upgraded technology actually unlocks a new unit");
        Check(newPlayer.Recruitment.All(p => actualPlayer.Recruitment.TryGetValue(p.Key, out var grant) && grant == p.Value), "old battle recruitment receives new technology");
        Check(slot.TechnologySnapshot!.SequenceEqual(current.TechnologySnapshot!), "resaved slot updates its technology binding");
        host = new(content, folder); Call("load", new { mode = 1, slot = 2 });
        var customized = session with { World = session.World with { Factions = session.World.Factions.Select(f => f.Id != session.PlayerFaction ? f
            : f with { Recruitment = new Dictionary<string, RecruitmentGrant> { ["custom.event"] = new("event") } }).ToArray() } };
        var kept = CampaignRecruitmentMigration.Refresh(customized, baseline.Session, current.Session);
        Check(kept.World.Factions.Single(f => f.Id == kept.PlayerFaction).Recruitment.ContainsKey("custom.event"), "technology migration preserves scenario recruitment grants");
        return checks;
    }
}
