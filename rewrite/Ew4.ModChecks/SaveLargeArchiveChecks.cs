using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Ew4.Mods;

internal static class SaveLargeArchiveChecks
{
    internal static object Run(string output)
    {
        Directory.CreateDirectory(output);
        int checks = 0;
        void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
        const long fileBytes = 128L * 1024 * 1024;
        const int fileCount = 9;
        string[] names = Enumerable.Range(0, fileCount).Select(i => $"recovery/{i:x32}/builtin/check/account.json").ToArray();
        byte[] block = new byte[65536];
        string Bundle(string name, byte value, bool badHash = false)
        {
            Array.Fill(block, value);
            string path = Path.Combine(output, name);
            using var stream = File.Create(path);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (long n = 0; n < fileBytes; n += block.Length) digest.AppendData(block);
            string hash = Convert.ToHexStringLower(digest.GetHashAndReset());
            foreach (string file in names)
            {
                using var entry = zip.CreateEntry("saves/" + file, CompressionLevel.Optimal).Open();
                for (long n = 0; n < fileBytes; n += block.Length) entry.Write(block);
            }
            using var info = zip.CreateEntry("export-info.json").Open();
            JsonSerializer.Serialize(info, new { format = "ew4-save-export", version = 1,
                files = names.Select((file, i) => new { path = "saves/" + file, bytes = fileBytes,
                    sha256 = badHash && i == fileCount - 1 ? new string('0', 64) : hash }) });
            return path;
        }
        var baseline = new ModBase(_ => [], [], "builtin/check");
        string saves = Path.Combine(output, "saves");
        var store = new ModStore(baseline, Path.Combine(output, "mods"), saves);
        SaveImportResult Import(string path, bool overwrite = false, bool preview = false)
        {
            using var stream = File.OpenRead(path);
            return store.ImportSaves(stream, overwrite, preview: preview);
        }
        string original = Bundle("original.zip", 65), changed = Bundle("changed.zip", 66), corrupt = Bundle("corrupt.zip", 67, true);
        Check(new FileInfo(original).Length < 40L * 1024 * 1024, "compressed archive below screenshot size");
        var preview = Import(original, preview: true);
        Check(preview.Bytes == fileCount * fileBytes && preview.Bytes > 1024L * 1024 * 1024 && !preview.Imported, "large preview exact total");
        Check(!Directory.Exists(saves), "preview leaves destination absent");
        var restored = Import(original);
        Check(restored.Imported && restored.Files == fileCount && restored.Bytes == preview.Bytes, "restore exceeds former aggregate limit");
        var conflicts = Import(changed);
        Check(!conflicts.Imported && conflicts.Conflicts == fileCount, "large overwrite still requires confirmation");
        long before = Directory.EnumerateFiles(saves, "*", SearchOption.AllDirectories).Count();
        restored = Import(changed, true);
        Check(restored.Imported && restored.Conflicts == fileCount, "overwritten originals exceed former rollback limit");
        var all = Directory.EnumerateFiles(saves, "*", SearchOption.AllDirectories).ToArray();
        Check(all.Length == before + fileCount, "each recovery generation keeps a separate original");
        string Hash(string path) { using var input = File.OpenRead(path); return Convert.ToHexStringLower(SHA256.HashData(input)); }
        var hashes = all.ToDictionary(p => p, Hash);
        Check(names.All(name => new FileInfo(Path.Combine(saves, name)).Length == fileBytes), "raw lengths preserved");
        using (var zip = ZipFile.OpenRead(original))
        using (var info = JsonDocument.Parse(zip.GetEntry("export-info.json")!.Open()))
        {
            string hash = info.RootElement.GetProperty("files")[0].GetProperty("sha256").GetString()!;
            Check(all.Except(names.Select(n => Path.Combine(saves, n.Replace('/', Path.DirectorySeparatorChar))))
                .All(p => hashes[p] == hash), "recovery originals retain complete original bytes");
        }
        try { Import(corrupt, true); throw new Exception("late bad hash accepted"); }
        catch (InvalidDataException e) { Check(e.Message.Contains("校验失败"), "late checksum failure rejected"); }
        Check(hashes.All(p => Hash(p.Key) == p.Value)
            && Directory.EnumerateFiles(saves, "*", SearchOption.AllDirectories).Count() == all.Length, "late failure preserves every destination and backup");
        using (var exported = File.Create(Path.Combine(output, "roundtrip.zip")))
        {
            var result = store.ExportSaves(exported, "large-archive-checks");
            Check(result.Files == fileCount * 2 && result.Bytes == fileCount * fileBytes * 2, "export keeps all large original and recovery files");
        }
        Check(Import(Path.Combine(output, "roundtrip.zip"), preview: true).Bytes == fileCount * fileBytes * 2, "own export above two GiB previews successfully");
        var spaceCheck = typeof(ModStore).GetMethod("CheckSaveDiskSpace", BindingFlags.NonPublic | BindingFlags.Static)!;
        try { spaceCheck.Invoke(null, [output, long.MaxValue - 16L * 1024 * 1024]); throw new Exception("disk budget ignored"); }
        catch (TargetInvocationException e) when (e.InnerException is IOException) { Check(true, "available-space budget rejects impossible staging"); }
        return new { checks, errors = 0, files = fileCount, uncompressedBytes = fileCount * fileBytes,
            archiveBytes = new FileInfo(original).Length, exportedBytes = fileCount * fileBytes * 2 };
    }
}
