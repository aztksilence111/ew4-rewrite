using System.Text.Json;
using Ew4.Client;

namespace Ew4.Mods;

public sealed record SaveImportGroup(string Identity, string Name, int Files, int Commanders, long Medals, int Battles, bool Current, bool SameFamily);

public sealed partial class ModStore
{
    private string? progressNotice;
    private static (string Identity, string Path)? ProgressPath(string path)
    {
        if (path.StartsWith("recovery/", StringComparison.Ordinal)) return null;
        var parts = path.Split('/');
        if (parts[0] == "mods" && parts.Length >= 4) return ($"mods/{parts[1]}/{parts[2]}", string.Join('/', parts.Skip(3)));
        if (parts[0] == "builtin" && parts.Length >= 3) return ($"builtin/{parts[1]}", string.Join('/', parts.Skip(2)));
        return ("builtin", path);
    }
    private static bool SameSaveFamily(string source, string target) => source == target
        || source.StartsWith("builtin/", StringComparison.Ordinal) && target == "builtin"
        || source.StartsWith("mods/", StringComparison.Ordinal) && target.StartsWith("mods/", StringComparison.Ordinal)
            && source.Split('/')[1] == target.Split('/')[1];
    private string ProgressPrefix => activeManifest == null ? "" : SaveIdentity(activeManifest) + "/";

    private SaveImportGroup[] ProgressGroups(Dictionary<string, byte[]> files)
        => ProgressGroups(files.Select(p => (p.Key, (Func<byte[]>)(() => p.Value))));

    private SaveImportGroup[] ProgressGroups(IEnumerable<(string Path, Func<byte[]> Read)> files)
    {
        var groups = files.Select(p => (Path: ProgressPath(p.Path), p.Read)).Where(p => p.Path != null)
            .GroupBy(p => p.Path!.Value.Identity, StringComparer.Ordinal);
        return groups.Select(group =>
        {
            int commanders = 0, battles = group.Count(p => p.Path!.Value.Path.EndsWith(".json", StringComparison.Ordinal)
                && (p.Path.Value.Path.StartsWith("saves/", StringComparison.Ordinal) || p.Path.Value.Path == "session.json"));
            long medals = 0;
            string name = group.Key == "builtin" || group.Key.StartsWith("builtin/", StringComparison.Ordinal) ? "原版" : group.Key.Split('/')[1];
            foreach (var file in group)
            {
                try
                {
                    if (file.Path!.Value.Path == "account.json")
                    {
                        using var document = JsonDocument.Parse(file.Read(), new JsonDocumentOptions { MaxDepth = 128 });
                        var account = document.RootElement;
                        if (account.TryGetProperty("roster", out var roster)) commanders = roster.GetArrayLength();
                        if (account.TryGetProperty("medals", out var money)) medals = money.GetInt64();
                    }
                    if (file.Path!.Value.Path == "session.json")
                    {
                        using var document = JsonDocument.Parse(file.Read(), new JsonDocumentOptions { MaxDepth = 128 });
                        if (document.RootElement.TryGetProperty("modName", out var modName) && modName.GetString() is { Length: > 0 } label) name = label;
                    }
                }
                catch (Exception error) when (Recoverable(error)) { }
            }
            return new SaveImportGroup(group.Key, name, group.Count(), commanders, medals, battles,
                group.Key == SaveIdentity(activeManifest), SameSaveFamily(group.Key, SaveIdentity(activeManifest)));
        }).OrderByDescending(p => p.Current).ThenByDescending(p => p.SameFamily).ThenBy(p => p.Identity, StringComparer.Ordinal).ToArray();
    }

    private ProgressMigration PrepareProgress(Dictionary<string, byte[]> files, string sourceIdentity, ClientGame target, bool accountOnly = false,
        string? targetIdentity = null, string? targetName = null)
    {
        var selected = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        foreach (var (path, bytes) in files)
        {
            var item = ProgressPath(path);
            if (item == null || item.Value.Identity != sourceIdentity || !IsProfileFile(item.Value.Path)) continue;
            string name = item.Value.Path;
            if (accountOnly && name != "account.json" && name != "account.json.bak"
                && !name.StartsWith("portraits/", StringComparison.Ordinal) && !name.StartsWith("item-textures/", StringComparison.Ordinal)) continue;
            selected.Add(name, bytes);
        }
        if (selected.Count == 0 || !selected.Keys.Any(p => p == "account.json" || p == "session.json" || p.StartsWith("saves/", StringComparison.Ordinal)))
            throw new InvalidDataException("所选来源没有可迁移的账户或战局");
        // Optional backups may be damaged independently of their live file. Keep the
        // original archive, but never turn such a backup into a live progress file.
        foreach (string name in selected.Keys.Where(p => p.EndsWith(".bak", StringComparison.Ordinal)).ToArray())
        {
            try { target.PrepareProgressMigration(new Dictionary<string, byte[]> { [name] = selected[name] }, sourceIdentity); }
            catch (Exception error) when (Recoverable(error))
            { selected.Remove(name); warnings.Add("未迁入不兼容的备份：" + name + "（" + error.Message + "）"); }
        }
        var migrated = target.PrepareProgressMigration(selected, sourceIdentity);
        string destination = targetIdentity ?? SaveIdentity(activeManifest);
        string currentAccount = CheckedSavePath((destination == "builtin" ? "" : destination + "/") + "account.json");
        if (migrated.Files.TryGetValue("account.json", out var incomingAccount) && File.Exists(currentAccount))
        {
            long previousRevision = -1;
            try
            {
                if (new FileInfo(currentAccount).Length <= SaveFileLimit)
                {
                    using var previous = JsonDocument.Parse(File.ReadAllBytes(currentAccount));
                    previousRevision = previous.RootElement.GetProperty("revision").GetInt64();
                }
            }
            catch (Exception error) when (Recoverable(error)) { }
            var incoming = JsonSerializer.Deserialize<Ew4.Core.PlayerAccount>(incomingAccount, ModFiles.Json)!;
            if (previousRevision >= incoming.Revision)
                migrated.Files["account.json"] = JsonSerializer.SerializeToUtf8Bytes(incoming with { Revision = checked(previousRevision + 1) }, ModFiles.Json);
        }
        if (!accountOnly) foreach (var (path, bytes) in files)
        {
            var item = ProgressPath(path);
            if (item == null || item.Value.Identity != sourceIdentity || !item.Value.Path.StartsWith("retention-", StringComparison.Ordinal)) continue;
            try
            {
                var retained = JsonSerializer.Deserialize<RetainedSave>(bytes, ModFiles.Json) ?? throw new InvalidDataException("备份损坏");
                if (retained.Identity != sourceIdentity || retained.Files == null || retained.Files.Count == 0
                    || retained.Files.Any(p => !IsProfileFile(p.Key) || p.Value == null)
                    || retained.Files.Values.Sum(p => (long)p.Length) > SaveTotalLimit / 2) throw new InvalidDataException("备份身份或内容无效");
                var prepared = target.PrepareProgressMigration(retained.Files, sourceIdentity);
                migrated.Files.Add(item.Value.Path, JsonSerializer.SerializeToUtf8Bytes(retained with {
                    Identity = targetIdentity ?? SaveIdentity(activeManifest), ModName = targetName ?? ContentName(activeManifest), Files = prepared.Files }, ModFiles.Json));
                warnings.AddRange(prepared.Warnings);
            }
            catch (Exception error) when (Recoverable(error))
            { warnings.Add("旧备份槽未迁入：" + item.Value.Path + "（" + error.Message + "）；原备份保留。"); }
        }
        if (migrated.Files.Count > 4096 || migrated.Files.Values.Any(p => p.LongLength > SaveFileLimit)
            || migrated.Files.Values.Sum(p => (long)p.Length) > SaveTotalLimit / 2)
            throw new InvalidDataException("迁移后的存档超过大小限制");
        return migrated with { Warnings = warnings.Concat(migrated.Warnings).Distinct(StringComparer.Ordinal).ToArray() };
    }

    private Dictionary<string, byte[]> ReadProgress(string identity)
    {
        if (identity != "builtin" && !System.Text.RegularExpressions.Regex.IsMatch(identity, @"^(?:mods/[a-z0-9_.-]+/[a-zA-Z0-9_.-]+|builtin/[a-zA-Z0-9_.-]+)$"))
            throw new InvalidDataException("存档来源无效");
        string directory = identity == "builtin" ? saves : CheckedSavePath(identity + "/account.json")[..^"account.json".Length];
        if (!Directory.Exists(directory)) return new(StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        string prefix = identity == "builtin" ? "" : identity + "/";
        long total = 0;
        foreach (string folder in new[] { directory, Path.Combine(directory, "portraits"), Path.Combine(directory, "item-textures") }
            .Concat(new[] { 0, 1, 2, 4 }.Select(m => Path.Combine(directory, "saves", "mode-" + m))))
        {
            if (!Directory.Exists(folder)) continue;
            CheckedSavePath(prefix + "account.json");
            foreach (string path in Directory.EnumerateFiles(folder))
            {
                string relative = Path.GetRelativePath(directory, path).Replace('\\', '/');
                if (!IsProfileFile(relative) && !System.Text.RegularExpressions.Regex.IsMatch(relative, @"^retention-[1-8]\.json$")) continue;
                string safe = CheckedSavePath(prefix + relative);
                long length = new FileInfo(safe).Length;
                if (length > SaveFileLimit || (total += length) > SaveTotalLimit / 2) throw new InvalidDataException("旧进度超过迁移大小限制");
                result.Add(prefix + relative, File.ReadAllBytes(safe));
            }
        }
        return result;
    }
    private string[] LegacyProgressIdentities(ModManifest? manifest)
    {
        string parent = manifest == null ? Path.Combine(saves, "builtin") : Path.Combine(saves, "mods", manifest.Id);
        if (!Directory.Exists(parent)) return [];
        return Directory.EnumerateDirectories(parent).Where(p => (File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0)
            .Select(p => Path.GetRelativePath(saves, p).Replace('\\', '/')).Where(p => p != SaveIdentity(manifest)).Order(StringComparer.Ordinal).ToArray();
    }
    private void InheritLegacyProgress(ClientGame next, ModManifest? manifest)
    {
        string identity = SaveIdentity(manifest);
        if (ReadProgress(identity).Count > 0) return;
        var candidates = LegacyProgressIdentities(manifest).Where(p => ReadProgress(p).Count > 0).ToArray();
        if (candidates.Length == 0) return;
        if (candidates.Length > 1)
        { progressNotice = "发现多个旧进度，请在存档管理中选择要继承的一份；原档均已保留。"; return; }
        try
        {
            var migrated = PrepareProgress(ReadProgress(candidates[0]), candidates[0], next,
                targetIdentity: identity, targetName: ContentName(manifest));
            string prefix = manifest == null ? "" : identity + "/";
            ApplySaveFiles(migrated.Files.ToDictionary(p => prefix + p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase));
            progressNotice = "已继承兼容的旧进度，旧存档保留。" + string.Join("", migrated.Warnings);
        }
        catch (Exception error) when (Recoverable(error))
        { progressNotice = "旧进度未迁入：" + error.Message + "。请在存档管理中选择仅继承账户，或导入备份。"; }
    }
}
