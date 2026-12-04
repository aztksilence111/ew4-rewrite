using System.Text.Json;
using Ew4.Core;

internal static class PreparedScenarioContentChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) throw new InvalidOperationException(label); }
        var world = WorldChecks.Example();
        var skill = LegacySkillParameters.Default.Skills.First();
        var overrides = new Dictionary<string, Dictionary<string, double>> {
            [skill.Key] = skill.Value.ToDictionary(p => p.Key, p => p.Value) };
        var stars = new Dictionary<string, int> { ["infantry"] = 7 };
        var equipment = new Dictionary<string, int> { ["attack"] = 2 };
        var grants = new Dictionary<string, RecruitmentGrant> { ["infantry"] = new() };
        int[] cells = [8];
        int[] targets = [0];
        var events = new[] { new ScriptedScenarioEvent { Id = "prepared", Effects = new ScenarioEffect[] {
            new() { Type = "unit_spawn", Unit = "reinforcement", Faction = "winner", Cells = cells,
                UnitTemplate = new(world.Units[0].Combatant, new()), Commander = "new.general",
                CommanderTemplate = new() { Definition = new() { Id = "person.1", Stars = stars,
                    Items = [new("test", "attack", 1) { AdditionalEffects = equipment }] }, Skills = overrides } },
            new() { Type = "faction_create", Faction = "new.country", TemplateFaction = "loser", Camp = "new", Name = "New country", Recruitment = grants },
            new() { Type = "victory_rules", VictoryRules = new() { Win = new() { Type = "cells_owned", Cells = targets } } }
        } } };
        string original = JsonSerializer.Serialize(events);
        var prepared = PreparedScenarioContent.Prepare(events);
        var unknownEvents = new[] { events[0] with { Effects = [events[0].Effects[0] with { CommanderTemplate =
            events[0].Effects[0].CommanderTemplate! with { Extensions = new(new Dictionary<string, ExtensionSkill>(), new UnknownRuntime()) } }] } };
        Check(ReferenceEquals(unknownEvents, PreparedScenarioContent.Prepare(unknownEvents)), "Unknown callback acquired shared content");
        Check(!PreparedScenarioContent.Owns(unknownEvents[0].Effects[0]), "Unknown callback input acquired an effect proof");
        Check(JsonSerializer.Serialize(prepared) == original, "Prepared content changed serialized rules");
        Check(ReferenceEquals(prepared, PreparedScenarioContent.Prepare(prepared)), "Prepared content rebuilt its catalog");
        Check(ReferenceEquals(prepared[0], ScenarioRules.Copy(prepared[0])), "Prepared event copied static payloads");
        Check(((ScenarioEventCatalog)prepared).MutableDefinitions.Count == 0, "Prepared catalog retained mutable definitions");
        var effect = prepared[0].Effects[0];
        Check(!PreparedScenarioContent.Owns(effect with { }), "Record clone inherited an ownership certificate");
        cells[0] = -1; targets[0] = -1; stars["infantry"] = -1; equipment["attack"] = -1;
        grants["infantry"] = new(""); overrides[skill.Key][skill.Value.First().Key] = -1;
        Check(JsonSerializer.Serialize(prepared) == original, "Caller mutation reached prepared content");
        var map = effect.CommanderTemplate!.Skills;
        string parameter = skill.Value.First().Key;
        map[skill.Key][parameter] = -1;
        map.Values.First()[parameter] = -2;
        map.First().Value[parameter] = -3;
        map.TryGetValue(skill.Key, out var detached); detached![parameter] = -4;
        Check(JsonSerializer.Serialize(prepared) == original, "Skill value access leaked the prepared backing store");
        Check(effect.CommanderTemplate.Rules("new.general").LegacySkills!.Skills[skill.Key][parameter] == skill.Value[parameter],
            "Prepared skill parameters changed after caller access");
        void ReadOnly(Action mutation)
        {
            try { mutation(); throw new InvalidOperationException("Prepared collection accepted mutation"); }
            catch (NotSupportedException) { checks++; }
        }
        ReadOnly(() => ((IList<int>)effect.Cells)[0] = 1);
        ReadOnly(() => ((IDictionary<string, int>)effect.CommanderTemplate.Definition.Stars)["infantry"] = 1);
        ReadOnly(() => ((IDictionary<string, int>)effect.CommanderTemplate.Definition.Items[0].AdditionalEffects!)["attack"] = 1);
        ReadOnly(() => ((IDictionary<string, RecruitmentGrant>)prepared[0].Effects[1].Recruitment!)["infantry"] = new());
        ReadOnly(() => ((IList<int>)prepared[0].Effects[2].VictoryRules!.Win.Cells)[0] = 1);
        // Deserialization and public record copies receive no static proof.
        var restored = JsonSerializer.Deserialize<ScriptedScenarioEvent[]>(original)!;
        Check(!ScenarioRules.IsFrozenDefinition(restored[0]), "Deserialized content received an ownership proof");
        var invalid = prepared[0] with { Condition = new() { Type = "unknown" } };
        try { ScenarioRules.ValidateDefinitions([invalid]); throw new InvalidOperationException("Invalid clone was accepted"); }
        catch (RuleViolation error) { Check(error.Code == "scenario.condition", "Invalid clone bypassed full definition validation"); }
        // Reference validity belongs to the current world, independently of static preparation.
        try
        {
            ScenarioRules.Validate(world with { ScenarioPlayerFaction = "winner", Cells = world.Cells.Take(3).ToArray(), ScenarioEvents = prepared });
            throw new InvalidOperationException("Prepared world references were not revalidated");
        }
        catch (RuleViolation error) { Check(error.Code == "scenario.reference", "Wrong dynamic reference failure: " + error.Code); }
        return checks;
    }
    private sealed class UnknownRuntime : IRuleScriptRuntime
    {
        public RuleScriptResult Run(string file, string function, RuleScriptContext context, Ew4Random random) => new(context.Value);
    }
}
