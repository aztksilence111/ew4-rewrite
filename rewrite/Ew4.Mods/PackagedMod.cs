using System.Text.Json;

namespace Ew4.Mods;

// These files are validated when building the signed APK and read from its assets.
public sealed class PackagedMod
{
    internal ModManifest Manifest { get; }
    internal byte[] ManifestBytes { get; }
    private readonly Func<string, byte[]> read;
    public string Key { get; }
    public long Bytes { get; }

    public PackagedMod(ModBase baseline, byte[] manifestBytes, Func<string, byte[]> read, long bytes)
    {
        Manifest = JsonSerializer.Deserialize<ModManifest>(manifestBytes, ModFiles.Json)
            ?? throw new InvalidDataException("随包 Mod 清单缺失");
        if (Manifest.Schema != 1 || Manifest.BaseRevision != baseline.Revision || bytes < 0)
            throw new InvalidDataException("随包 Mod 与基础资源不匹配");
        ModFiles.Identifier(Manifest.Id);
        foreach (string path in Manifest.Files.Keys)
            if (!ModFiles.RuntimePath(ModFiles.PathName(path))) throw new InvalidDataException("随包 Mod 资源路径无效");
        Key = ModFiles.Hash(manifestBytes);
        ManifestBytes = manifestBytes;
        this.read = read;
        Bytes = bytes;
    }

    internal byte[] Read(string path) => path == "mod.json" ? ManifestBytes : read(ModFiles.PathName(path));
}
