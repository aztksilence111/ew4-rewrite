using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Ew4.Mods;

public sealed partial class ModStore
{
    private sealed class SaveImportStage : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "ew4-save-stage-" + Guid.NewGuid().ToString("N"));

        internal SaveImportStage(long bytes) => CheckSaveDiskSpace(directory, bytes);

        private string Next()
        {
            Directory.CreateDirectory(directory);
            return Path.Combine(directory, Guid.NewGuid().ToString("N"));
        }

        internal string Store(byte[] bytes)
        {
            string path = Next(); File.WriteAllBytes(path, bytes); return path;
        }

        internal string Extract(ZipArchiveEntry entry, string expectedHash)
        {
            string path = Next();
            using var input = entry.Open();
            using var output = File.Create(path);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(65536);
            try
            {
                long bytes = 0; int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if ((bytes += count) > entry.Length) throw new InvalidDataException("存档解压数据超出登记长度：" + entry.FullName);
                    output.Write(buffer, 0, count); hash.AppendData(buffer, 0, count);
                }
                if (bytes != entry.Length) throw new InvalidDataException("存档长度不符：" + entry.FullName);
                if (!string.Equals(Convert.ToHexStringLower(hash.GetHashAndReset()), expectedHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("存档文件校验失败：" + entry.FullName);
            }
            finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
            return path;
        }

        public void Dispose()
        {
            // This private directory only contains generated staging names.
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static void CheckSaveDiskSpace(string path, long required)
    {
        // Select the actual mount (not just "/" on Android/Linux). Space can
        // change after this advisory check; staged writes and rollback still
        // handle I/O failures. Some platform providers expose no drive metrics.
        long? available = null;
        try
        {
            string full = Path.GetFullPath(path);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var drive = DriveInfo.GetDrives().Where(d => full.StartsWith(
                Path.EndsInDirectorySeparator(d.Name) ? d.Name : d.Name + Path.DirectorySeparatorChar, comparison))
                .OrderByDescending(d => d.Name.Length).FirstOrDefault();
            if (drive != null) available = drive.AvailableFreeSpace;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { }
        if (available.HasValue && available.Value < checked(required + 16L * 1024 * 1024))
            throw new IOException("存档导入空间不足：需额外 " + ((required + 1048575) / 1048576) + " MiB，另需保留16 MiB");
    }

    private static void CopySaveFile(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string temporary = target + ".import-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var input = File.OpenRead(source))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { input.CopyTo(output, 65536); output.Flush(true); }
            File.Move(temporary, target, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static bool SameSaveFile(string left, string right)
    {
        if (new FileInfo(left).Length != new FileInfo(right).Length) return false;
        using var a = File.OpenRead(left); using var b = File.OpenRead(right);
        return SHA256.HashData(a).AsSpan().SequenceEqual(SHA256.HashData(b));
    }

    // Restore large archives without keeping incoming or rollback data in RAM.
    // Every hash is verified before this method; all originals are flushed to
    // recovery before the first live replacement, and retained after success.
    private void ApplyStagedSaveFiles(Dictionary<string, string> files)
    {
        string recovery = "recovery/" + Guid.NewGuid().ToString("N") + "/";
        var originals = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        long incomingBytes = 0, originalBytes = 0, largestFile = 0;
        foreach (var (name, incoming) in files)
        {
            string target = CheckedSavePath(name);
            long incomingSize = new FileInfo(incoming).Length;
            if (File.Exists(target))
            {
                long size = new FileInfo(target).Length;
                if (SameSaveFile(target, incoming)) continue;
                string backup = CheckedSavePath(recovery + Regex.Replace(name, @"^(?:recovery/[a-f0-9]{32}/)+", ""));
                // Different recovery generations can have the same suffix.
                // Keep each original separately so rollback remains exact.
                if (originals.Values.Contains(backup, StringComparer.OrdinalIgnoreCase))
                    backup = CheckedSavePath("recovery/" + Guid.NewGuid().ToString("N") + "/" + Regex.Replace(name, @"^(?:recovery/[a-f0-9]{32}/)+", ""));
                originals[name] = backup;
                originalBytes = checked(originalBytes + size);
                largestFile = Math.Max(largestFile, size);
            }
            else originals[name] = null;
            incomingBytes = checked(incomingBytes + incomingSize);
            largestFile = Math.Max(largestFile, incomingSize);
        }
        // Staging already occupies disk. Reserve incoming files, retained
        // originals and one atomic-copy/rollback temporary before any backup.
        if (originals.Count == 0) return;
        CheckSaveDiskSpace(saves, checked(incomingBytes + originalBytes + largestFile));
        foreach (var (name, backup) in originals)
            if (backup != null) CopySaveFile(CheckedSavePath(name), backup);
        var changed = new List<string>();
        try
        {
            foreach (string name in originals.Keys)
            {
                CopySaveFile(files[name], CheckedSavePath(name)); changed.Add(name);
            }
        }
        catch
        {
            foreach (string name in changed.AsEnumerable().Reverse())
            {
                string? backup = originals[name];
                string target = CheckedSavePath(name);
                if (backup == null) { if (File.Exists(target)) File.Delete(target); }
                else CopySaveFile(backup, target);
            }
            throw;
        }
    }
}
