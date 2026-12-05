using System.Reflection;
using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Persistence;

internal static class OriginalAnimationChecks
{
    public static int Run(string root, string output)
    {
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) throw new InvalidOperationException("Original animations: " + label); }
        byte[] Read(string path) => File.ReadAllBytes(Path.Combine(root, "rewrite/data", path.StartsWith("data/") ? "legacy/" + path[5..] : path));
        var content = new ClientContent(Read, Directory.GetFiles(Path.Combine(root, "rewrite/data/original"), "*.btl"));
        var start = content.Start("campaign1_02b", null);
        var initial = start.Session.World;
        var shooter = initial.Units.Single(u => u.Cell == 2544);
        var map = new HexMap(initial.Width, initial.Height);
        var victim = initial.Units.First(u => u.Owner != shooter.Owner
            && initial.Factions.Single(f => f.Id == u.Owner).Camp != initial.Factions.Single(f => f.Id == shooter.Owner).Camp
            && map.Distance(shooter.Cell, u.Cell) >= shooter.Combatant.Profile.MinimumRange
            && map.Distance(shooter.Cell, u.Cell) <= shooter.Combatant.Profile.MaximumRange);
        string profile = Path.Combine(output, "profile");
        Directory.CreateDirectory(Path.Combine(profile, "saves/mode-1"));
        var fixtures = new List<object>();
        int slot = 0;
        foreach (var (kind, offense, defense) in new[] {
            ("normal", false, false), ("offensive", true, false), ("defensive", false, true), ("both", true, true), ("kill", false, false) })
        {
            slot++;
            var world = initial with { Units = initial.Units.Select(u =>
                u.Id == shooter.Id ? u with { Combatant = u.Combatant with { Skills = u.Combatant.Skills.Append(Ew4Combat.Skill(31)).Distinct().ToArray() } }
                : u.Id == victim.Id ? u with { Combatant = u.Combatant with { Skills = u.Combatant.Skills.Append(Ew4Combat.Skill(32)).Distinct().ToArray(),
                    Health = kind == "kill" ? 1 : u.Combatant.Health } } : u).ToArray() };
            BattlePreview preview = null!;
            for (ulong seed = 1; seed < 100000; seed++)
            {
                world = world with { RandomState = seed };
                preview = WorldBattle.Preview(world, world.Revision, shooter.Id, victim.Id, start.Rules.Battle);
                if (preview.Main.OffensiveProc == offense && preview.Main.DefensiveProc == defense) break;
            }
            Check(preview.Main.OffensiveProc == offense && preview.Main.DefensiveProc == defense, kind + " deterministic trigger");
            byte[] saved = JsonSerializer.SerializeToUtf8Bytes(new ClientSlot("campaign1_02b", null,
                SessionSave.Encode(start.Session with { World = world })), ClientGame.Json);
            string path = Path.Combine(profile, $"saves/mode-1/slot-{slot}.json"); File.WriteAllBytes(path, saved);
            string backend = Path.Combine(output, "backend-" + kind);
            Directory.CreateDirectory(Path.Combine(backend, "saves/mode-1"));
            File.WriteAllBytes(Path.Combine(backend, $"saves/mode-1/slot-{slot}.json"), saved);
            var host = new ClientGame(content, backend);
            JsonElement Call(string route, object command)
            {
                using var result = JsonDocument.Parse(host.Dispatch("/api/" + route, JsonSerializer.Serialize(command, ClientGame.Json)));
                Check(result.RootElement.GetProperty("ok").GetBoolean(), kind + " " + route);
                return result.RootElement.GetProperty("data").Clone();
            }
            void Combat(JsonElement value, string label)
            {
                Check(value.GetProperty("offensiveProc").GetBoolean() == offense, label + " offense flag");
                Check(value.GetProperty("defensiveProc").GetBoolean() == defense, label + " defense flag");
                Check(value.GetProperty("critical").GetBoolean() == (offense && !defense), label + " critical keeps defense cancellation");
                Check(value.GetProperty("damage").GetInt32() == preview.Main.DefenderDamage, label + " resolved damage");
            }
            var before = Call("load", new { slot, mode = 1 });
            var plan = new AiUnitPlan(world.Revision, shooter.Id, world.AiRandomState, world.AiRandomState,
                [new(new AiStrikeCommand(world.Revision, shooter.Id, victim.Id), 1)]);
            var method = typeof(ClientGame).GetMethod("AiCombat", BindingFlags.Instance | BindingFlags.NonPublic,
                null, [typeof(WorldState), typeof(AiUnitPlan)], null)!;
            Combat(JsonSerializer.SerializeToElement(method.Invoke(host, [world, plan]), ClientGame.Json), kind + " AI");
            var after = Call("action", new { op = "attack", revision = before.GetProperty("revision").GetInt64(), unit = shooter.Id, target = victim.Id });
            Combat(after.GetProperty("combat"), kind + " player");
            var remaining = after.GetProperty("units").EnumerateArray().FirstOrDefault(u => u.GetProperty("id").GetString() == victim.Id);
            int health = remaining.ValueKind == JsonValueKind.Undefined ? 0 : remaining.GetProperty("health").GetInt32();
            Check(health == Math.Max(0, (kind == "kill" ? 1 : victim.Combatant.Health) - preview.Main.DefenderDamage), kind + " real health deduction");
            if (kind == "kill")
                Check(after.GetProperty("notices").EnumerateArray().Any(n => n.GetProperty("kind").GetString() == "battle.kill"
                    && n.GetProperty("target").GetString() == shooter.Id), "kill cue identifies surviving winner");
            fixtures.Add(new { kind, slot, attacker = shooter.Id, defender = victim.Id, damage = preview.Main.DefenderDamage,
                healthAfter = health, offensiveProc = offense, defensiveProc = defense });
        }
        File.WriteAllText(Path.Combine(output, "fixtures.json"), JsonSerializer.Serialize(new { fixtures, checks, errors = 0 }, ClientGame.Json));
        return checks;
    }
}
