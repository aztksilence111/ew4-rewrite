namespace Ew4.Legacy;

internal static class NumericDefaultTemplates
{
    internal static bool Unchanged(string path, byte[] data) => path switch
    {
        SkillSettings.Path => SkillSettings.IsDefault(data),
        EquipmentSettings.Path => EquipmentSettings.IsDefault(data),
        _ => false
    };
}
