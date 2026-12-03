using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ew4.Mods;

public sealed record SaveImportResult(int Files, long Bytes, int Conflicts, bool Imported,
    SaveImportGroup[]? Groups = null, string? TargetIdentity = null, string? TargetName = null,
    string[]? Warnings = null, string? Problem = null, bool Preview = false);

public sealed partial class ModStore
{
    public const long MaximumSaveArchiveBytes = 512L * 1024 * 1024;
    private const long SaveFileLimit = 256L * 1024 * 1024, SaveTotalLimit = 1024L * 1024 * 1024;
    private static bool IsSaveFile(string path)
    {
        try { ModFiles.PathName(path); }
        catch (InvalidDataException) { return false; }
        return Regex.IsMatch(path, @"^(?:recovery/[a-f0-9]{32}/)?(?:(?:mods/[a-z0-9_.-]+/[a-zA-Z0-9_.-]+|builtin/[a-zA-Z0-9_.-]+)/)?(?:(?:saves/mode-[0124]/)?(?:account\.json|session\.json|slot-[0-6]\.json)(?:\.bak)?|retention-[1-8]\.json|(?:portraits|item-textures)/(?:library\.json|[a-f0-9]{64}\.png))$");
    }

    private string CheckedSavePath(string relative)
    {
        string path = ModFiles.Under(saves, relative);
        if (Directory.Exists(path)) throw new InvalidDataException("存档目标是目录");
        for (string? part = path; part != null && part.Length >= saves.Length; part = Path.GetDirectoryName(part))
            if ((File.Exists(part) || Directory.Exists(part)) && (File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("存档路径不能经过链接目录");
        if (path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("存档不能写入Mod安装目录");
        return path;
    }

    public SaveImportResult ImportSaves(Stream input, bool overwrite = false, string mode = "restore",
        string? sourceIdentity = null, bool preview = false, bool accountOnly = false)
    {
        lock (gate)
        {
            if (input.CanSeek && input.Length > MaximumSaveArchiveBytes)
                throw new InvalidDataException("存档ZIP超过512MiB");
            using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
            if (archive.Entries.Count > 4097) throw new InvalidDataException("存档包文件过多");
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
                if (!entries.TryAdd(entry.FullName, entry)) throw new InvalidDataException("存档包有重复路径");
            if (!entries.TryGetValue("export-info.json", out var info) || info.Length > 4 * 1024 * 1024)
                throw new InvalidDataException("请选择由存档导出功能生成的ZIP");
            using var metadata = JsonDocument.Parse(ReadBounded(info, 4 * 1024 * 1024));
            var manifest = metadata.RootElement;
            if (manifest.GetProperty("format").GetString() != "ew4-save-export" || manifest.GetProperty("version").GetInt32() != 1)
                throw new InvalidDataException("不支持此存档包格式");
            var selected = new Dictionary<string, (ZipArchiveEntry Entry, string Hash)>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var record in manifest.GetProperty("files").EnumerateArray())
            {
                string name = record.GetProperty("path").GetString() ?? "";
                if (!name.StartsWith("saves/", StringComparison.Ordinal) || !IsSaveFile(name[6..]) || !entries.TryGetValue(name, out var entry))
                    throw new InvalidDataException("存档包包含无效路径或缺少文件");
                CheckedSavePath(name[6..]);
                long size = record.GetProperty("bytes").GetInt64();
                if (size < 0 || entry.Length != size) throw new InvalidDataException("存档登记长度不符：" + name);
                if (size > SaveFileLimit) throw new InvalidDataException("单个存档解压后超过256MiB：" + name);
                if ((total += size) > SaveTotalLimit) throw new InvalidDataException("存档包解压后合计超过1GiB");
                string hash = record.GetProperty("sha256").GetString() ?? "";
                if (!Regex.IsMatch(hash, "\\A[0-9a-fA-F]{64}\\z")) throw new InvalidDataException("无效存档校验值：" + name);
                if (!selected.TryAdd(name[6..], (entry, hash))) throw new InvalidDataException("存档清单包含重复路径");
            }
            if (entries.Count != selected.Count + 1 || selected.Count == 0) throw new InvalidDataException("存档包有未登记文件或没有存档");
            if (mode is not ("restore" or "current")) throw new InvalidDataException("未知存档导入方式");
            // All declarations are checked before decompression. Stage one file
            // at a time rather than retaining the whole archive in managed RAM.
            using var stage = new SaveImportStage();
            var files = selected.ToDictionary(p => p.Key, p => stage.Extract(p.Value.Entry, p.Value.Hash), StringComparer.OrdinalIgnoreCase);
            var groups = ProgressGroups(files.Select(p => (p.Key, (Func<byte[]>)(() => File.ReadAllBytes(p.Value)))));
            string[] warnings = [];
            string? problem = null;
            var originals = files;
            if (mode == "current")
            {
                try
                {
                    if (sourceIdentity == null || !groups.Any(g => g.Identity == sourceIdentity)) throw new InvalidDataException("请选择一份来源进度");
                    // Migration needs decoded game state; exclude unrelated
                    // namespaces and recovery history from that working set.
                    var sourceFiles = files.Where(p => ProgressPath(p.Key)?.Identity == sourceIdentity)
                        .Where(p => !accountOnly || ProgressPath(p.Key)!.Value.Path is "account.json" or "account.json.bak"
                            || ProgressPath(p.Key)!.Value.Path.StartsWith("portraits/", StringComparison.Ordinal)
                            || ProgressPath(p.Key)!.Value.Path.StartsWith("item-textures/", StringComparison.Ordinal)).ToArray();
                    if (sourceFiles.Sum(p => new FileInfo(p.Value).Length) > SaveTotalLimit / 2)
                        throw new InvalidDataException("所选进度超过512MiB迁移预算，请先按原位置恢复");
                    var source = sourceFiles.ToDictionary(p => p.Key, p => File.ReadAllBytes(p.Value), StringComparer.OrdinalIgnoreCase);
                    var migrated = PrepareProgress(source, sourceIdentity, CreateGame(activeKey, activeManifest), accountOnly);
                    warnings = migrated.Warnings;
                    files = migrated.Files.ToDictionary(p => ProgressPrefix + p.Key, p => stage.Store(p.Value), StringComparer.OrdinalIgnoreCase);
                    total = migrated.Files.Values.Sum(p => (long)p.Length);
                }
                catch (Exception error) when (preview && Recoverable(error)) { problem = error.Message; }
            }
            else if (!groups.Any(g => g.Current)) warnings = ["备份会按原位置恢复；其中没有当前内容的进度。若要在当前版本继续游玩，请选择“迁入当前版本”。"];
            int conflicts = files.Count(f => File.Exists(CheckedSavePath(f.Key)));
            int selectedCount = files.Count;
            SaveImportResult Result(bool imported) => new(selectedCount, total, conflicts, imported, groups,
                SaveIdentity(activeManifest), ContentName(activeManifest), warnings, problem, preview);
            if (preview || conflicts > 0 && !overwrite) return Result(false);
            if (mode == "current")
            {
                string recovery = "recovery/" + Guid.NewGuid().ToString("N") + "/";
                foreach (var (name, bytes) in originals.Where(p => !p.Key.StartsWith("recovery/", StringComparison.Ordinal))) files.Add(recovery + name, bytes);
                if (files.Values.Sum(p => new FileInfo(p).Length) > SaveTotalLimit) throw new InvalidDataException("迁移及原始备份解压后合计超过1GiB");
            }
            ApplyStagedSaveFiles(files);
            game = null;
            return Result(true);
        }
    }

    private static byte[] ReadBounded(ZipArchiveEntry entry, long maximum)
    {
        if (entry.Length > maximum) throw new InvalidDataException("存档文件过大");
        using var input = entry.Open(); using var output = new MemoryStream();
        byte[] buffer = new byte[65536]; long total = 0; int count;
        while ((count = input.Read(buffer)) > 0)
        {
            if ((total += count) > maximum) throw new InvalidDataException("存档解压数据超出限制");
            output.Write(buffer, 0, count);
        }
        if (total != entry.Length) throw new InvalidDataException("存档长度不符");
        return output.ToArray();
    }

    private static void WriteSaveFile(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".import-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(bytes); stream.Flush(true); }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    // All input is checked before changing live files; retain overwritten bytes and roll back on I/O failure.
    private void ApplySaveFiles(Dictionary<string, byte[]> files, IEnumerable<string>? remove = null)
    {
        var names = files.Keys.Concat(remove ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var originals = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (string name in names)
        {
            string path = CheckedSavePath(name);
            if (File.Exists(path) && (new FileInfo(path).Length > SaveFileLimit || (total += new FileInfo(path).Length) > SaveTotalLimit))
                throw new InvalidDataException("原存档过大，无法建立恢复副本");
            byte[]? original = File.Exists(path) ? File.ReadAllBytes(path) : null;
            if (original != null && files.TryGetValue(name, out var incoming) && original.SequenceEqual(incoming)) continue;
            originals[name] = original;
        }
        foreach (var (name, bytes) in originals)
            if (bytes != null) WriteSaveFile(CheckedSavePath("recovery/" + Guid.NewGuid().ToString("N") + "/"
                + Regex.Replace(name, @"^(?:recovery/[a-f0-9]{32}/)+", "")), bytes);
        try
        {
            foreach (var (name, bytes) in files.Where(p => originals.ContainsKey(p.Key))) WriteSaveFile(CheckedSavePath(name), bytes);
            foreach (string name in originals.Keys.Except(files.Keys, StringComparer.OrdinalIgnoreCase)) File.Delete(CheckedSavePath(name));
        }
        catch
        {
            foreach (var (name, bytes) in originals)
                if (bytes == null) File.Delete(CheckedSavePath(name)); else WriteSaveFile(CheckedSavePath(name), bytes);
            throw;
        }
    }
}
