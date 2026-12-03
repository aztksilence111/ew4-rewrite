using System.Text.Json;
using System.IO.Compression;
using Ew4.Client;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Persistence;

internal static class DuplicateEquipmentChecks
{
    public static int RunMod(string root, string package)
    {
        using var zip = ZipFile.OpenRead(package);
        byte[] Read(string path)
        {
            string relative = path.StartsWith("data/", StringComparison.Ordinal) ? "legacy/" + path[5..] : path;
            var entry = zip.GetEntry(relative);
            if (entry == null) return File.ReadAllBytes(Path.Combine(root, "rewrite/data", relative));
            using var stream = entry.Open(); using var bytes = new MemoryStream(); stream.CopyTo(bytes); return bytes.ToArray();
        }
        var battles = Directory.EnumerateFiles(Path.Combine(root, "rewrite/data/original"), "*.btl").Select(Path.GetFileName)
            .Concat(zip.Entries.Where(e => e.FullName.StartsWith("original/", StringComparison.Ordinal) && e.FullName.EndsWith(".btl", StringComparison.Ordinal))
                .Select(e => Path.GetFileName(e.FullName))).Select(name => name!).Distinct(StringComparer.Ordinal);
        var content = new ClientContent(Read, battles);
        var rules = content.Catalogs.Accounts.Rules();
        var owned = content.Catalogs.Accounts.FromDefinition(content.Catalogs.Runtime.Commanders.Keys.First(), "mod.duplicate") with { Items = [] };
        var item = rules.Items.Values.First(i => !i.Consumable && !i.RequiresFlagSkill);
        var account = new PlayerAccount { Id = "local", ContentRevision = content.Catalogs.Accounts.SourceRevision,
            Roster = [owned], Inventory = new Dictionary<string, long> { [item.Id] = 2 } };
        for (int n = 0; n < 2; n++) account = AccountCommanders.Equip(account, account.Revision, owned.Id, item.Id, rules);
        if (AccountCommanders.Resolve(account.Roster.Single(), rules).Items.Count != 2) throw new InvalidOperationException("Real Mod duplicate equipment failed");
        var limited = rules with { EquipmentPolicy = new() { AllowDuplicates = false } };
        var one = AccountCommanders.Unequip(account, account.Revision, owned.Id, item.Id, limited);
        bool rejected = false;
        try { AccountCommanders.Equip(one, one.Revision, owned.Id, item.Id, limited); } catch (RuleViolation) { rejected = true; }
        if (!rejected || one.Roster.Single().Items.Count != 1) throw new InvalidOperationException("Real Mod duplicate policy failed");
        return 2;
    }
    public static int Run(string root)
    {
        int checks = 0;
        void Check(bool value, string label) { checks++; if (!value) throw new InvalidOperationException("Duplicate equipment: " + label); }
        void Reject(Action action, string label)
        {
            bool rejected = false;
            try { action(); } catch (RuleViolation) { rejected = true; } catch (JsonException) { rejected = true; }
            Check(rejected, label);
        }
        byte[] Read(string path) => File.ReadAllBytes(Path.Combine(root, "rewrite/data",
            path.StartsWith("data/", StringComparison.Ordinal) ? "legacy/" + path[5..] : path));
        var content = new ClientContent(Read, ["conquest1"]);
        var rules = content.Catalogs.Accounts.Rules();
        var owned = content.Catalogs.Accounts.FromDefinition(1, "duplicate.audit") with { Items = [] };
        const string item = "ew4.item.20";
        var account = new PlayerAccount { Id = "local", ContentRevision = content.Catalogs.Accounts.SourceRevision,
            Roster = [owned], Inventory = new Dictionary<string, long> { [item] = 4, ["ew4.item.0"] = 2, ["ew4.item.10001"] = 2 } };
        var one = AccountCommanders.Equip(account, account.Revision, owned.Id, item, rules);
        var two = AccountCommanders.Equip(one, one.Revision, owned.Id, item, rules);
        Check(two.Roster.Single().Items.SequenceEqual(new[] { item, item }) && two.Inventory[item] == 4, "two identical IDs and inventory preserved");
        Check(account.Roster.Single().Items.Count == 0, "input account unchanged");
        var resolved = AccountCommanders.Resolve(two.Roster.Single(), rules);
        Check(Ew4Commander.Resolve(resolved, "infantry").AttackEquipment == 2 * rules.Items[item].Value, "both copies affect combat");
        Reject(() => AccountCommanders.Equip(two, two.Revision, owned.Id, item, rules), "total slot limit remains");
        var highLimit = rules with { EquipmentPolicy = new() { MaximumCopiesPerCommander = 8 } };
        highLimit.Validate();
        Reject(() => AccountCommanders.Equip(two, two.Revision, owned.Id, item, highLimit), "copy limit above slot count is legal but slots still limit equipment");
        var expanded = highLimit with { EquipmentCapacity = 10 };
        var stocked = account with { Inventory = new Dictionary<string, long> { [item] = 10 } };
        for (int n = 0; n < 8; n++) stocked = AccountCommanders.Equip(stocked, stocked.Revision, owned.Id, item, expanded);
        Check(stocked.Roster.Single().Items.Count == 8, "expanded slots support high duplicate limits");
        Reject(() => AccountCommanders.Equip(stocked, stocked.Revision, owned.Id, item, expanded), "expanded slots still respect smaller duplicate limit");
        var off = AccountCommanders.Unequip(two, two.Revision, owned.Id, item, rules);
        Check(off.Roster.Single().Items.SequenceEqual(new[] { item }), "unequip removes exactly one copy");
        Check(AccountCommanders.Unequip(off, off.Revision, owned.Id, item, rules).Roster.Single().Items.Count == 0, "second copy unequips independently");
        var scarce = one with { Inventory = new Dictionary<string, long> { [item] = 1 } };
        Reject(() => AccountCommanders.Equip(scarce, scarce.Revision, owned.Id, item, rules), "cannot reuse owned copy");
        var disabled = rules with { EquipmentPolicy = new() { AllowDuplicates = false } };
        Reject(() => AccountCommanders.Equip(one, one.Revision, owned.Id, item, disabled), "duplicate switch enforced");
        Check(AccountCommanders.Resolve(two.Roster.Single(), disabled).Items.Count == 2
            && AccountCommanders.Unequip(two, two.Revision, owned.Id, item, disabled).Roster.Single().Items.Count == 1,
            "tightened policy permits existing save and removal");
        var limited = rules with { EquipmentCapacity = 5, EquipmentPolicy = new() { MaximumCopiesPerCommander = 3 } };
        var three = AccountCommanders.Equip(two, two.Revision, owned.Id, item, limited);
        Check(three.Roster.Single().Items.Count == 3, "configurable third copy");
        Reject(() => AccountCommanders.Equip(three, three.Revision, owned.Id, item, limited), "copy limit enforced independently of slots");
        Check(AccountCommanders.Equip(three, three.Revision, owned.Id, "ew4.item.0", limited).Roster.Single().Items.Count == 4, "different items remain available");
        var unlimited = limited with { EquipmentCapacity = null, EquipmentPolicy = new() };
        Check(AccountCommanders.Equip(three, three.Revision, owned.Id, item, unlimited).Roster.Single().Items.Count == 4, "null copy limit uses capacity only");
        Reject(() => new EquipmentPolicy { MaximumCopiesPerCommander = 0 }.Validate(), "zero invalid");
        Reject(() => new EquipmentPolicy { MaximumCopiesPerCommander = -1 }.Validate(), "negative invalid");
        Reject(() => new MetagameRules { Equipment = null! }.Validate(), "null policy invalid");
        var horse = AccountCommanders.Equip(account, account.Revision, owned.Id, "ew4.item.0", disabled);
        Reject(() => AccountCommanders.Equip(horse, horse.Revision, owned.Id, "ew4.item.10001", disabled), "legacy aliases cannot bypass copy limit");
        Check(AccountCommanders.Equip(horse, horse.Revision, owned.Id, "ew4.item.10001", rules).Roster.Single().Items.Count == 2, "legacy aliases work by default");
        var plain = new Commander { Id = "core" };
        var equipped = Ew4Commander.Equip(plain, rules.Items[item], 3);
        Check(Ew4Commander.Equip(equipped, rules.Items[item], 3).Items.Count == 2, "core default accepts duplicates");
        Reject(() => Ew4Commander.Equip(equipped, rules.Items[item], 3, disabled.EquipmentPolicy), "core policy enforced");

        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new { schema = 1, apiVersion = 2, metagame = "rewrite/duplicate-policy.json" });
        ClientContent Configured(string json) => new(path => path == "rewrite/extension.json" ? manifest
            : path == "rewrite/duplicate-policy.json" ? System.Text.Encoding.UTF8.GetBytes(json) : Read(path), ["conquest1"]);
        var custom = Configured("{\"schema\":1,\"equipment\":{\"allowDuplicates\":false,\"maximumCopiesPerCommander\":2}}");
        Check(!custom.Catalogs.Accounts.Rules().EquipmentPolicy.AllowDuplicates, "Mod configuration reaches runtime rules");
        Check(Configured("{\"schema\":1,\"equipment\":{\"maximumCopiesPerCommander\":8}}").Catalogs.Accounts.Rules().EquipmentPolicy.MaximumCopiesPerCommander == 8,
            "Mod accepts limits higher than current slot count");
        Reject(() => Configured("{\"schema\":1,\"equipment\":{\"maximumCopiesPerCommander\":0}}"), "invalid Mod limit rejected at load");
        Reject(() => Configured("{\"schema\":1,\"equipment\":{\"maximumCopiesPerCommander\":1.5}}"), "fractional Mod limit rejected");
        Reject(() => Configured("{\"schema\":1,\"equipment\":{\"maximumCopiesPerCommander\":\"2\"}}"), "string Mod limit rejected");

        var start = content.Start("conquest1", "fra", account);
        var target = start.Session.World.Units.First(u => u.Owner == start.Session.PlayerFaction && u.CommanderId == null
            && u.Combatant.Profile.Category == "infantry" && start.Session.World.Cells[u.Cell].Owner == u.Owner);
        var session = start.Session with { RosterDeployments = start.Session.RosterDeployments.Select(q => q with { Limit = 10 }).ToArray() };
        session = RosterDeployment.Deploy(session, session.Revision, target.Id, owned.Id, start.Rules.Roster).State;
        var baseline = session.World.Units.Single(u => u.Id == target.Id);
        for (int n = 0; n < 2; n++) session = BattleEquipment.Change(session, session.Revision, target.Id, owned.Id, item, true, start.Rules.Roster).State;
        var unit = session.World.Units.Single(u => u.Id == target.Id);
        Check(unit.Combatant.AttackBonus == baseline.Combatant.AttackBonus + rules.Items[item].Value * 2, "battle applies both copies");
        Check(unit.Acted == baseline.Acted && unit.RemainingMovement == baseline.RemainingMovement && session.World.RandomState == start.Session.World.RandomState,
            "equipment does not refill actions or consume RNG");
        var decoded = SessionSave.Decode(SessionSave.Encode(session), new(session.ContentRevision, session.World.ContentRevision, session.Account.ContentRevision));
        Check(decoded.Account.Roster.Single().Items.SequenceEqual(new[] { item, item }), "session save roundtrip preserves duplicates");
        var removed = BattleEquipment.Change(decoded, decoded.Revision, target.Id, owned.Id, item, false, start.Rules.Roster).State;
        Check(removed.Account.Roster.Single().Items.Count == 1
            && removed.World.Units.Single(u => u.Id == target.Id).Combatant.AttackBonus == baseline.Combatant.AttackBonus + rules.Items[item].Value,
            "battle removal leaves one copy and one effect");
        var synced = BattleEquipment.SynchronizeAccount(start.Session, session.Account, start.Rules.Roster);
        Check(synced.Account.Roster.Single().Items.Count == 2, "older session accepts current duplicate equipment");
        return checks;
    }
}
