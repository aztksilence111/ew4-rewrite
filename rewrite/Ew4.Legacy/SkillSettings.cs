using System.Text.Json;
using Ew4.Core;

namespace Ew4.Legacy;

public sealed record SkillSetting(int Id, string? Name = null, double? Multiplier = null, int? Bonus = null,
    int? Percent = null, int? Gain = null, int? Maximum = null)
{
    internal Dictionary<string, double> Parameters()
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        if (Multiplier.HasValue) result.Add("multiplier", Multiplier.Value);
        if (Bonus.HasValue) result.Add("bonus", Bonus.Value);
        if (Percent.HasValue) result.Add("percent", Percent.Value);
        if (Gain.HasValue) result.Add("gain", Gain.Value);
        if (Maximum.HasValue) result.Add("maximum", Maximum.Value);
        return result;
    }
}

public sealed class SkillSettings
{
    public const string Path = "rewrite/SkillSettings.json";
    private static readonly Lazy<Dictionary<int, SkillSetting>> defaults = new(() =>
        ExtensionLoader.ParseJson<SkillSetting[]>(System.Text.Encoding.UTF8.GetBytes(NumericSettingsDefaults.Skills)).ToDictionary(s => s.Id));
    private static bool Same(SkillSetting row, SkillSetting standard) => row == standard;
    internal static bool IsDefault(byte[] data)
    {
        var rows = ExtensionLoader.ParseJson<SkillSetting[]>(data);
        return rows.Length == defaults.Value.Count && rows.All(r => r != null) && rows.Select(r => r.Id).Distinct().Count() == rows.Length
            && rows.All(r => defaults.Value.TryGetValue(r.Id, out var standard) && Same(r, standard));
    }
    public Dictionary<string, Dictionary<string, double>> Parameters { get; } = new(StringComparer.Ordinal);
    public Dictionary<int, string> Names { get; } = [];
    public SkillSettings(SkillSetting[] rows)
    {
        if (rows.Length > 40) throw new RuleViolation("legacy.skill_parameters", "Too many skill rows");
        var ids = new HashSet<int>();
        foreach (var row in rows)
        {
            if (row == null || !ids.Add(row.Id) || row.Name?.Length > 256)
                throw new RuleViolation("legacy.skill_parameters", "Invalid or duplicate skill settings");
            var values = row.Parameters();
            string id = Ew4Combat.Skill(row.Id);
            _ = LegacySkillParameters.FromOverrides(new Dictionary<string, Dictionary<string, double>> { [id] = values });
            if (defaults.Value.TryGetValue(row.Id, out var standard) && Same(row, standard)) continue;
            Parameters.Add(id, values);
            if (row.Name != null) Names.Add(row.Id, row.Name);
        }
    }
}
