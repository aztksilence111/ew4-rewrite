using System.IO.Compression;
using System.Text.Json;
using Ew4.Client;
using Ew4.Core;

internal static class CommanderOwnershipChecks
{
    public static int Run(string root, string stage, string? originalPackage = null, string? output = null)
    {
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) throw new InvalidOperationException("Commander ownership: " + label); }
        using var archive = ZipFile.OpenRead(originalPackage ?? Directory.GetFiles(Path.Combine(root, "颓垣饿鸠/dist/0.1.41"), "*.ew4mod").Single());
        string prefix = archive.GetEntry("assets/performance-mod/mod.json") != null ? "assets/performance-mod/"
            : archive.GetEntry("assets/bundled/mod.json") != null ? "assets/bundled/" : "";
        byte[] Read(string path)
        {
            string relative = path.StartsWith("data/", StringComparison.Ordinal) ? "legacy/" + path[5..] : path;
            var entry = archive.GetEntry(prefix + relative);
            if (entry == null) return File.ReadAllBytes(Path.Combine(root, "rewrite/data", relative));
            using var stream = entry.Open(); using var bytes = new MemoryStream(); stream.CopyTo(bytes); return bytes.ToArray();
        }
        using var manifest = JsonDocument.Parse(Read("mod.json"));
        var scenarios = manifest.RootElement.GetProperty("scenarios").EnumerateArray().Select(s => s.GetString()!).ToArray();
        var original = new ClientContent(Read, scenarios);
        var content = new ClientContent(path => {
            string relative = path.StartsWith("data/", StringComparison.Ordinal) ? "legacy/" + path[5..] : path;
            string patch = Path.Combine(stage, relative);
            return File.Exists(patch) ? File.ReadAllBytes(patch) : Read(path);
        }, scenarios);
        var policy = content.Extensions.Metagame;
        Check(policy.CommanderOwnershipAliases.Count == 17, "all 17 scenario aliases configured, including later northern events");
        Check(policy.CommanderIdentity("ew4.commander.57209") == "ew4.commander.50270", "Sun scenario identity maps to roster identity");
        Check(policy.CommanderIdentity("ew4.commander.57208") == "ew4.commander.1006", "Wu scenario identity maps to roster identity");
        Check(content.Extensions.Revision != original.Extensions.Revision, "ownership configuration changes logic fingerprint");
        void RejectPolicy(Dictionary<string, string>? aliases)
        {
            try { new MetagameRules { CommanderOwnershipAliases = aliases! }.Validate(); throw new InvalidOperationException("Invalid aliases accepted"); }
            catch (RuleViolation e) { Check(e.Code == "metagame.configuration", "invalid alias configuration rejected"); }
        }
        RejectPolicy(null); RejectPolicy(new() { ["a"] = "a" }); RejectPolicy(new() { ["a"] = "b", ["b"] = "c" });
        RejectPolicy(new() { ["a"] = "b", ["b"] = "a" }); RejectPolicy(new() { ["a"] = "" });
        string folder = output ?? Path.Combine(root, "build/commander-ownership-20261118/qa/profiles");
        Directory.CreateDirectory(folder);
        string profile = Path.Combine(folder, "account.json");
        PlayerAccount Seed(ClientContent source, string owned, string offered) => new() {
            Id = "ownership-check", ContentRevision = source.Catalogs.Accounts.SourceRevision,
            Medals = 100_000_000, Badges = 100_000_000,
            Roster = [source.Catalogs.Accounts.FromDefinition(int.Parse(owned.Split('.').Last()), "owned." + owned)],
            CommanderOffers = new Dictionary<int, IReadOnlyList<string>> { [2] = [offered] }
        };
        ClientGame Host(PlayerAccount account, ClientContent source)
        {
            File.WriteAllBytes(profile, JsonSerializer.SerializeToUtf8Bytes(account, ClientGame.Json));
            return new(source, folder);
        }
        JsonElement Call(ClientGame host, string route, object? command = null, string? error = null)
        {
            using var doc = JsonDocument.Parse(host.Dispatch("/api/" + route, JsonSerializer.Serialize(command ?? new { }, ClientGame.Json)));
            var response = doc.RootElement;
            Check(response.GetProperty("ok").GetBoolean() == (error == null), route + ": " + response.GetRawText()[..Math.Min(180, response.GetRawText().Length)]);
            if (error != null) Check(response.GetProperty("code").GetString() == error, error);
            return response.GetProperty(error == null ? "data" : "code").Clone();
        }
        var buggy = Host(Seed(original, "ew4.commander.50270", "ew4.commander.57209"), original);
        var duplicate = Call(buggy, "commander", new { op = "recruit", group = 2, commander = "ew4.commander.57209", revision = 0 });
        Check(duplicate.GetProperty("roster").GetArrayLength() == 2, "published 0.1.41 reproduces a second Sun purchase");
        var buggyWu = Host(Seed(original, "ew4.commander.1006", "ew4.commander.57208"), original);
        Check(Call(buggyWu, "commander", new { op = "recruit_badge", group = 2, commander = "ew4.commander.57208", revision = 0 })
            .GetProperty("roster").GetArrayLength() == 2, "old package reproduces a second Wu purchase");
        var staleOffers = Seed(content, "ew4.commander.50270", "ew4.commander.57209") with {
            Roster = [], CommanderOffers = new Dictionary<int, IReadOnlyList<string>> {
                [0] = ["ew4.commander.57208"], [1] = ["ew4.commander.1006"],
                [2] = ["ew4.commander.50270", "ew4.commander.57209"] } };
        var deduplicated = Call(Host(staleOffers, content), "headquarters").GetProperty("offers")
            .EnumerateObject().SelectMany(p => p.Value.EnumerateArray()).Select(p => policy.CommanderIdentity(p.GetString()!)).ToArray();
        Check(deduplicated.Length == 2 && deduplicated.Distinct().Count() == 2, "stale offers deduplicated within and across all sections");
        foreach (string op in new[] { "recruit", "recruit_badge" })
        {
            var host = Host(Seed(content, "ew4.commander.57209", "ew4.commander.50270") with { Roster = [] }, content);
            var bought = Call(host, "commander", new { op, group = 2, commander = "ew4.commander.50270", revision = 0 });
            Check(bought.GetProperty("roster").GetArrayLength() == 1, "first Sun purchase succeeds with " + op);
            byte[] before = File.ReadAllBytes(profile);
            Call(host, "commander", new { op, group = 2, commander = "ew4.commander.57209", revision = 1 }, "account.recruit");
            Check(before.SequenceEqual(File.ReadAllBytes(profile)), "second Sun purchase cannot change account");
        }
        foreach (var (alias, canonical) in policy.CommanderOwnershipAliases)
        {
            var sources = content.Catalogs.Runtime.SourceTrees.GetProperty("def_commander.xml").GetProperty("children").EnumerateArray();
            Check(sources.Single(e => "ew4.commander." + e.GetProperty("attributes").GetProperty("id").GetString() == alias)
                .GetProperty("attributes").GetProperty("drawlots").GetString() == "0", "scenario alias excluded from draw: " + alias);
            foreach (var (owned, offered) in new[] { (alias, canonical), (canonical, alias) })
            {
                var seeded = Seed(content, owned, offered);
                var host = Host(seeded, content);
                byte[] before = File.ReadAllBytes(profile);
                var hq = Call(host, "headquarters");
                Check(!hq.GetProperty("offers").EnumerateObject().SelectMany(p => p.Value.EnumerateArray()).Any(), "saved owned alias offer hidden");
                foreach (string op in new[] { "recruit", "recruit_badge" })
                    Call(host, "commander", new { op, group = 2, commander = offered, revision = 0 }, "account.recruit");
                Check(before.SequenceEqual(File.ReadAllBytes(profile)), "rejected purchase preserves exact account bytes and both balances");
                var refreshed = Call(host, "commander", new { op = "refresh", group = 2, revision = 0 });
                Check(refreshed.GetProperty("offers").EnumerateObject().SelectMany(p => p.Value.EnumerateArray())
                    .All(id => policy.CommanderIdentity(id.GetString()!) != policy.CommanderIdentity(owned)), "refresh excludes owned person");
                var restarted = Call(new ClientGame(content, folder), "headquarters");
                Check(restarted.GetProperty("roster")[0].GetProperty("definitionId").GetString() == owned, "old definition ID preserved after save and restart");
            }
        }
        // Existing duplicate rosters remain readable; no person or trained instance is silently deleted.
        var old = Seed(content, "ew4.commander.50270", "ew4.commander.57209");
        old = old with { Roster = old.Roster.Append(content.Catalogs.Accounts.FromDefinition(57209, "old.second") with { Training = 9 }).ToArray() };
        var preserved = Call(Host(old, content), "headquarters");
        Check(preserved.GetProperty("roster").GetArrayLength() == 2 && preserved.GetProperty("roster")[1].GetProperty("training").GetInt32() == 9,
            "existing duplicate instances and training preserved");
        // Distinct people are not merged by translated name; only the explicit Mod mapping applies.
        Check(new MetagameRules().CommanderIdentity("ew4.commander.57209") == "ew4.commander.57209", "unconfigured IDs retain default independent identity");
        var rewardRules = policy with { Objectives = policy.Objectives.Append(new MetagameObjective("ownership.probe", "achievement", "probe", "probe",
            [new("commanderOwned")], new ObjectiveReward { Commanders = ["ew4.commander.50270"] })).ToArray() };
        var rewards = new ClientContent(path => path == "rewrite/portrait-preview-metagame.json"
            ? JsonSerializer.SerializeToUtf8Bytes(rewardRules, ClientGame.Json) : Read(path), scenarios);
        var rewardAccount = Seed(rewards, "ew4.commander.57209", "ew4.commander.50270") with { CompletedObjectives = ["ownership.probe"] };
        var rewardHost = Host(rewardAccount, rewards);
        byte[] rewardBefore = File.ReadAllBytes(profile);
        Call(rewardHost, "objectives", new { op = "claim", offer = "ownership.probe", revision = 0 }, "objectives.commander_owned");
        Check(rewardBefore.SequenceEqual(File.ReadAllBytes(profile)), "reward alias cannot bypass ownership or mutate account");
        return checks;
    }
}
