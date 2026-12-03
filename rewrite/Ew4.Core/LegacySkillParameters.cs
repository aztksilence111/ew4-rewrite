using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Ew4.Core;

public sealed partial class LegacySkillParameters
{
    [ThreadStatic] private static OverrideCache? lastOverrides;
    private sealed record OverrideCache(Dictionary<string, Dictionary<string, double>> Values, LegacySkillParameters Result)
    {
        internal bool Matches(IReadOnlyDictionary<string, Dictionary<string, double>> source)
        {
            if (source.Count != Values.Count) return false;
            foreach (var skill in source)
            {
                if (skill.Value == null || !Values.TryGetValue(skill.Key, out var values) || values.Count != skill.Value.Count) return false;
                foreach (var p in skill.Value)
                    if (!values.TryGetValue(p.Key, out double value)
                        || BitConverter.DoubleToInt64Bits(value) != BitConverter.DoubleToInt64Bits(p.Value)) return false;
            }
            return true;
        }
    }
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> Skills { get; }
    public static LegacySkillParameters Default { get; } = Defaults();

    private LegacySkillParameters(Dictionary<string, IReadOnlyDictionary<string, double>> skills) =>
        Skills = new ReadOnlyDictionary<string, IReadOnlyDictionary<string, double>>(skills);

    private static IReadOnlyDictionary<string, double> Values(params (string key, double value)[] values) =>
        new ReadOnlyDictionary<string, double>(values.ToDictionary(p => p.key, p => p.value, StringComparer.Ordinal));

    public static LegacySkillParameters FromOverrides(IReadOnlyDictionary<string, Dictionary<string, double>> overrides)
    {
        if (overrides == null) throw new RuleViolation("legacy.skill_parameters", "Missing skill parameter map");
        // Compare owned value snapshots, never a content ID or mutable dictionary
        // identity. The result exposes read-only maps; cloned scenario templates
        // can reuse it without rebuilding every original skill's defaults.
        bool standard = overrides.GetType() == typeof(Dictionary<string, Dictionary<string, double>>)
            || overrides.GetType() == typeof(ReadOnlyDictionary<string, Dictionary<string, double>>);
        if (standard && lastOverrides?.Matches(overrides) == true)
        { RuleMetrics.Count("legacy.skillParameterCacheHits"); return lastOverrides.Result; }
        var skills = Default.Skills.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        foreach (var skill in overrides)
        {
            if (!Default.Skills.TryGetValue(skill.Key, out var defaults) || skill.Value == null)
                throw new RuleViolation("legacy.skill_parameters", "Unsupported original skill: " + skill.Key);
            ValidateValues(skill.Key, skill.Value);
            var values = defaults.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            foreach (var parameter in skill.Value)
            {
                values[parameter.Key] = parameter.Value;
            }
            skills[skill.Key] = new ReadOnlyDictionary<string, double>(values);
        }
        var result = new LegacySkillParameters(skills);
        if (standard) lastOverrides = new(overrides.ToDictionary(p => p.Key,
            p => p.Value.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal), StringComparer.Ordinal), result);
        return result;
    }

    internal static void ValidateValues(string skill, IReadOnlyDictionary<string, double> values)
    {
        if (!Default.Skills.TryGetValue(skill, out var defaults))
            throw new RuleViolation("legacy.skill_parameters", "Unsupported original skill: " + skill);
        foreach (var parameter in values)
        {
            double value = parameter.Value, maximum = parameter.Key == "bonus" ? 1000 : 100;
            if (!defaults.ContainsKey(parameter.Key) || double.IsNaN(value) || double.IsInfinity(value)
                || value < 0 || value > maximum || parameter.Key != "multiplier" && value != Math.Truncate(value))
                throw new RuleViolation("legacy.skill_parameters", "Invalid parameter: " + skill + "." + parameter.Key);
        }
    }

    public float Multiplier(int skill) => (float)Skills[Ew4Combat.Skill(skill)]["multiplier"];
    public int Bonus(int skill) => (int)Skills[Ew4Combat.Skill(skill)]["bonus"];
    public int Percent(int skill) => (int)Skills[Ew4Combat.Skill(skill)]["percent"];
    public int Gain(int skill) => (int)Skills[Ew4Combat.Skill(skill)]["gain"];
    public int Maximum(int skill) => (int)Skills[Ew4Combat.Skill(skill)]["maximum"];
}
