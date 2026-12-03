using System.Text.Json;
using Ew4.Core;
using Ew4.Persistence;

namespace Ew4.Client;

public sealed record ProgressMigration(Dictionary<string, byte[]> Files, string[] Warnings);

public sealed partial class ClientGame
{
    // Pure preparation: never reads or writes the destination account, starts a turn,
    // settles a battle, or consumes the saved RNG. The store commits only after every
    // selected live account and battle has passed validation.
    public ProgressMigration PrepareProgressMigration(IReadOnlyDictionary<string, byte[]> files, string sourceIdentity)
    {
        lock (gate)
        {
            var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var warnings = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (name, bytes) in files)
            {
                if (name is "account.json" or "account.json.bak")
                {
                    var account = JsonSerializer.Deserialize<PlayerAccount>(bytes, Json)
                        ?? throw new RuleViolation("account.format", "账户存档损坏：" + name);
                    if (account.CommanderBases == null && account.Roster.Count > 0)
                        warnings.Add("旧账户未记录将领基础能力，保留已有星级、移动和培养；技能与装备定义读取当前内容。");
                    account = RefreshAccountDefinitions(account);
                    ValidateReusableAccount(account);
                    result[name] = JsonSerializer.SerializeToUtf8Bytes(account with {
                        ContentRevision = content.Catalogs.Accounts.SourceRevision,
                        Revision = checked(account.Revision + 1) }, Json);
                }
                else if (name.EndsWith(".json", StringComparison.Ordinal) || name.EndsWith(".json.bak", StringComparison.Ordinal))
                {
                    if (name.StartsWith("portraits/", StringComparison.Ordinal) || name.StartsWith("item-textures/", StringComparison.Ordinal))
                    { result[name] = bytes; continue; }
                    var slot = JsonSerializer.Deserialize<ClientSlot>(bytes, Json)
                        ?? throw new RuleViolation("save.format", "战局存档损坏：" + name);
                    if (slot.SaveIdentity != null && slot.SaveIdentity != sourceIdentity)
                        throw new RuleViolation("save.mod", "战局标识与所选来源不符：" + name);
                    if (!content.Scenarios.Any(s => s.Id == slot.Scenario))
                        throw new RuleViolation("save.missing_definition", "当前内容没有存档所需的关卡：" + slot.Scenario);
                    var current = content.Start(slot.Scenario, slot.Country, localPlayers: slot.LocalPlayers, technologySnapshot: slot.TechnologySnapshot);
                    using var document = JsonDocument.Parse(slot.Session);
                    var payload = document.RootElement.GetProperty("payload");
                    var world = payload.GetProperty("world").GetProperty("payload");
                    var saved = SessionSave.Decode(slot.Session, new(payload.GetProperty("contentRevision").GetString()!,
                        world.GetProperty("contentRevision").GetString()!, payload.GetProperty("account").GetProperty("contentRevision").GetString()!));
                    var reused = ReuseSnapshot(saved, current);
                    ValidateProgressStructure(reused, current.Session);
                    bool changed = saved.ContentRevision != current.Session.ContentRevision;
                    reused = RefreshSavedProfiles(reused, slot.RuleProfiles);
                    if (changed) warnings.Add(slot.RuleProfiles == null
                        ? "此旧战局未记录基础数值，保留战场数值以保护培养和临时效果；修改后的基础数值在新战局生效。"
                        : "已按记录的基础数值更新兵种，保留培养、已受伤害和已消耗行动；地图、部署和剧情快照保留，新开局使用完整的新内容。");
                    result[name] = JsonSerializer.SerializeToUtf8Bytes(slot with { Session = SessionSave.Encode(reused),
                        SaveIdentity = saveIdentity, ModName = modName, MovementHistory = changed ? null : slot.MovementHistory,
                        RuleProfiles = slot.RuleProfiles == null ? null : RuleProfiles(reused.World) }, Json);
                }
                else result[name] = bytes;
            }
            return new(result, warnings.ToArray());
        }
    }

    private static void ValidateProgressStructure(GameSession state, GameSession current)
    {
        if (JsonSerializer.Serialize(state.World.UnitLayers, Json) != JsonSerializer.Serialize(current.World.UnitLayers, Json))
            throw new RuleViolation("layers.save", "兵种层结构不兼容，不能迁移此战局；可单独迁移账户进度");
        if (JsonSerializer.Serialize(state.World.Construction, Json) != JsonSerializer.Serialize(current.World.Construction, Json))
            throw new RuleViolation("construction.save", "建设规则结构不兼容，不能迁移此战局；可单独迁移账户进度");
    }
}
