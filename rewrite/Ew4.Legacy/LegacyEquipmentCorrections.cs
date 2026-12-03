using Ew4.Core;

namespace Ew4.Legacy;

public static partial class LegacyEquipmentCorrections
{
    private const string OriginalItemHash = "ded737008eef2b8fefd1347d65d0e3fc9f051e82eb88f71bf2200247e9b80adc";
    public static bool IsOriginal(string hash) => string.Equals(hash, OriginalItemHash, StringComparison.OrdinalIgnoreCase);

    public static Equipment Apply(Equipment item, string name)
    {
        // Keep raw imported assets intact; correct the known base game's runtime semantics.
        string effect = item.Effect == Ew4Commander.Effect(1) ? Ew4Commander.Effect(2)
            : item.Effect == Ew4Commander.Effect(2) ? Ew4Commander.Effect(1) : item.Effect;
        return item with { Effect = effect, Value = Values.GetValueOrDefault(name, item.Value) };
    }
}
