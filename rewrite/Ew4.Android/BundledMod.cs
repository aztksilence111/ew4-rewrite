#if EW4_PACKAGED_MOD
using System.Text.Json;
using Ew4.Mods;

namespace Ew4.Android;

public sealed partial class MainActivity
{
    private sealed record BundledModDescriptor(string Key, long Bytes);

    private PackagedMod CreateBundledMod(ModBase baseline)
    {
        using var descriptor = Assets!.Open("performance-test.json");
        var info = JsonSerializer.Deserialize<BundledModDescriptor>(descriptor, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("随包 Mod 信息缺失");
        byte[] Read(string path)
        {
            using var input = Assets.Open("performance-mod/" + path);
            using var output = new MemoryStream();
            input.CopyTo(output);
            return output.ToArray();
        }
        var packaged = new PackagedMod(baseline, Read("mod.json"), Read, info.Bytes);
        if (packaged.Key != info.Key) throw new InvalidDataException("随包 Mod 版本不匹配");
        return packaged;
    }
}
#endif
