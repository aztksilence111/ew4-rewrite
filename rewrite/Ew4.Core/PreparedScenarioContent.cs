using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Ew4.Core;

// Content preparation owns every nested payload before sharing a definition.
// Certificates belong to exact effects, never a caller's ID or record clone.
internal static class PreparedScenarioContent
{
    private sealed class Certificate { internal bool Validated; }
    private static readonly ConditionalWeakTable<ScenarioEffect, Certificate> effects = new();
    internal static bool Owns(ScenarioEffect effect) => effects.TryGetValue(effect, out _);
    internal static bool IsValidated(ScenarioEffect effect) => effects.TryGetValue(effect, out var proof) && proof.Validated;
    internal static void Validated(ScenarioEffect effect)
    { if (effects.TryGetValue(effect, out var proof)) proof.Validated = true; }

    internal static IReadOnlyList<ScriptedScenarioEvent> Prepare(IReadOnlyList<ScriptedScenarioEvent> source)
    {
        if (source.SelectMany(ScenarioRules.Effects).Any(e => e.CommanderTemplate?.Extensions?.Scripts is { SupportsPlanningQueries: false }))
        { RuleMetrics.Count("content.scenario.callbackFallback"); return source; }
        if (source is ScenarioEventCatalog catalog && catalog.MutableDefinitions.Count == 0) return catalog;
        var prepared = source.Select(e => ScenarioRules.Copy(e with {
            Effects = e.Effects.Select(Effect).ToArray(),
            InsufficientResourcesEffects = e.InsufficientResourcesEffects.Select(Effect).ToArray(),
            Popup = e.Popup == null ? null : e.Popup with { Choices = e.Popup.Choices.Select(c => c with {
                Effects = c.Effects.Select(Effect).ToArray() }).ToArray() }
        })).ToArray();
        RuleMetrics.Count("content.scenario.preparedDefinitions", prepared.Length);
        return ScenarioEventCatalog.Copy(prepared);
    }

    private static ScenarioEffect Effect(ScenarioEffect source)
    {
        if (Owns(source)) return source;
        var commander = source.CommanderTemplate;
        var copy = source with {
            Cells = Array.AsReadOnly(source.Cells.ToArray()),
            ExcludedUnits = Array.AsReadOnly(source.ExcludedUnits.ToArray()),
            UnitTemplate = source.UnitTemplate == null ? null : source.UnitTemplate with {
                Combatant = FrozenCombatants.Copy(source.UnitTemplate.Combatant) },
            CommanderTemplate = commander == null ? null : commander with {
                Definition = commander.Definition with {
                    Skills = Array.AsReadOnly(commander.Definition.Skills.ToArray()),
                    SkillSlots = Array.AsReadOnly(commander.Definition.SkillSlots.ToArray()),
                    LegacySkillOverrides = Array.AsReadOnly(commander.Definition.LegacySkillOverrides.ToArray()),
                    Stars = ReadOnly(commander.Definition.Stars),
                    Items = Array.AsReadOnly(commander.Definition.Items.Select(item => item with {
                        SkillSlots = item.SkillSlots == null ? null : Array.AsReadOnly(item.SkillSlots.ToArray()),
                        AdditionalEffects = item.AdditionalEffects == null ? null : ReadOnly(item.AdditionalEffects)
                    }).ToArray()) },
                Skills = commander.Skills is PreparedSkillOverrides prepared ? prepared : new PreparedSkillOverrides(commander.Skills),
                TitleHealing = ReadOnly(commander.TitleHealing) },
            Recruitment = source.Recruitment == null ? null : ReadOnly(source.Recruitment),
            VictoryRules = source.VictoryRules == null ? null : Victory(source.VictoryRules)
        };
        effects.Add(copy, new());
        return copy;
    }
    private static IReadOnlyDictionary<K, V> ReadOnly<K, V>(IReadOnlyDictionary<K, V> values) where K : notnull =>
        new ReadOnlyDictionary<K, V>(values.ToDictionary(p => p.Key, p => p.Value));
    private static ExtensionVictoryRules Victory(ExtensionVictoryRules rules)
    {
        VictoryCondition Condition(VictoryCondition value) => value with {
            Conditions = Array.AsReadOnly(value.Conditions.Select(Condition).ToArray()),
            Cells = Array.AsReadOnly(value.Cells.ToArray()), Units = Array.AsReadOnly(value.Units.ToArray()),
            Factions = Array.AsReadOnly(value.Factions.ToArray()) };
        return rules with { Win = Condition(rules.Win), Lose = rules.Lose == null ? null : Condition(rules.Lose),
            MajorVictory = rules.MajorVictory == null ? null : Condition(rules.MajorVictory) };
    }
}

// Keep the existing JSON and CLR value type (Dictionary) for skill overrides.
// A prepared map returns detached value dictionaries; its owned backing maps
// and compiled parameters are never exposed to callers or script adapters.
internal sealed class PreparedSkillOverrides : IReadOnlyDictionary<string, Dictionary<string, double>>
{
    private readonly Dictionary<string, Dictionary<string, double>> values;
    internal LegacySkillParameters Parameters { get; }
    internal PreparedSkillOverrides(IReadOnlyDictionary<string, Dictionary<string, double>> source)
    {
        values = source.ToDictionary(p => p.Key, p => new Dictionary<string, double>(p.Value, StringComparer.Ordinal), StringComparer.Ordinal);
        Parameters = LegacySkillParameters.FromOverrides(values);
    }
    internal PreparedSkillOverrides(LegacySkillParameters source)
    {
        values = source.Skills.ToDictionary(p => p.Key, p => p.Value.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal), StringComparer.Ordinal);
        Parameters = source;
    }
    public int Count => values.Count;
    public IEnumerable<string> Keys => values.Keys;
    public IEnumerable<Dictionary<string, double>> Values => values.Values.Select(v => new Dictionary<string, double>(v, StringComparer.Ordinal));
    public Dictionary<string, double> this[string key] => new(values[key], StringComparer.Ordinal);
    public bool ContainsKey(string key) => values.ContainsKey(key);
    public bool TryGetValue(string key, out Dictionary<string, double> value)
    {
        if (values.TryGetValue(key, out var found)) { value = new(found, StringComparer.Ordinal); return true; }
        value = null!; return false;
    }
    public IEnumerator<KeyValuePair<string, Dictionary<string, double>>> GetEnumerator() => values.Select(p =>
        new KeyValuePair<string, Dictionary<string, double>>(p.Key, new(p.Value, StringComparer.Ordinal))).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
