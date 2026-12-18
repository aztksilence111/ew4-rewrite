using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Ew4.Core;

// Own the event sequence and immutable ID index, not a proof of the whole world.
// Complex mutable payloads are copied on every snapshot and revalidated on every
// use. Only the existing independently frozen definitions can skip static checks.
internal sealed class ScenarioEventCatalog : IReadOnlyList<ScriptedScenarioEvent>
{
    private readonly ScriptedScenarioEvent[] events;
    private readonly HashSet<string> eventIds;
    internal bool ContainsEvent(string id) => eventIds.Contains(id);
    internal IReadOnlyDictionary<string, ScriptedScenarioEvent> ById { get; }
    internal IReadOnlyList<ScriptedScenarioEvent> MutableDefinitions { get; }
    internal ScenarioLocationReferences Locations { get; }
    internal IReadOnlyList<ScriptedScenarioEvent> ReferenceDefinitions { get; }
    internal IReadOnlyList<ScenarioEffect> Effects { get; }
    internal IReadOnlyList<ScenarioEffect> ArmyEffects { get; }
    internal bool? SupportsPlanningQueries { get; }
    private readonly ScenarioCondition?[] leadingRoundConditions;
    private readonly object roundGate = new();
    private readonly Dictionary<int, IReadOnlyList<ScriptedScenarioEvent>> roundCandidates = new();
    private readonly ConditionalWeakTable<FrozenEventIds, Dictionary<int, IReadOnlyList<ScriptedScenarioEvent>>> pending = new();
    internal IReadOnlyList<ScriptedScenarioEvent> EvaluationCandidates(WorldState world)
    {
        if (MutableDefinitions.Count != 0 || world.TriggeredScenarioEvents is not FrozenEventIds fired)
            return EvaluationCandidates(world.Round);
        lock (roundGate)
        {
            var rounds = pending.GetOrCreateValue(fired);
            if (rounds.TryGetValue(world.Round, out var cached)) return cached;
            var remaining = EvaluationCandidates(world.Round).Where(ev => ev.Repeat != null || !fired.Contains(ev.Id)).ToArray();
            if (rounds.Count == 4) rounds.Clear();
            RuleMetrics.Count("scenario.pendingCatalogPrepared", remaining.Length);
            return rounds[world.Round] = remaining;
        }
    }

    // Only prune a condition that the original left-to-right evaluator would
    // reach before any other predicate or script. Dynamic conditions still run
    // after every effect, including retries of blocked reinforcement events.
    private static ScenarioCondition? LeadingRound(ScriptedScenarioEvent ev)
    {
        if (!ScenarioRules.IsFrozenDefinition(ev)) return null;
        var condition = ev.Condition;
        while (condition.Type == "all" && condition.Conditions.Count > 0)
            condition = condition.Conditions[0];
        return condition.Type == "round" ? condition : null;
    }

    internal IReadOnlyList<ScriptedScenarioEvent> EvaluationCandidates(int round)
    {
        lock (roundGate)
        {
            if (roundCandidates.TryGetValue(round, out var cached)) return cached;
            var candidates = new List<ScriptedScenarioEvent>(events.Length);
            for (int i = 0; i < events.Length; i++)
                if (leadingRoundConditions[i] is not { } gate || ScenarioRules.Compare(round, gate.Compare, gate.Value))
                    candidates.Add(events[i]);
            // Bound retained rounds. The catalog owns immutable definitions;
            // this cache never retains worlds, condition results or Lua VMs.
            if (roundCandidates.Count == 4) roundCandidates.Clear();
            return roundCandidates[round] = Array.AsReadOnly(candidates.ToArray());
        }
    }

    private ScenarioEventCatalog(ScriptedScenarioEvent[] events, ScenarioEventCatalog? identity = null)
    {
        if (identity == null) ScenarioRules.ValidateDefinitions(events);
        this.events = events;
        leadingRoundConditions = events.Select(LeadingRound).ToArray();
        eventIds = identity?.eventIds ?? events.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        ById = events.ToDictionary(e => e.Id, StringComparer.Ordinal);
        MutableDefinitions = Array.AsReadOnly(events.Where(e => !ScenarioRules.IsFrozenDefinition(e)).ToArray());
        Locations = identity?.Locations ?? new(events);
        ReferenceDefinitions = Array.AsReadOnly(events.Where(ScenarioRules.NeedsWorldReferences).ToArray());
        Effects = Array.AsReadOnly(events.SelectMany(ScenarioRules.Effects).ToArray());
        ArmyEffects = Array.AsReadOnly(Effects.Where(e => e.Type is "unit_spawn" or "unit_remove" or "commander_assign" or "commander_detach").ToArray());
        // Only fully owned payloads can certify the adapters of this catalog.
        // Raw and partially frozen templates continue to be inspected on use.
        SupportsPlanningQueries = MutableDefinitions.Count == 0
            ? Effects.All(e => e.CommanderTemplate?.Extensions?.Scripts?.SupportsPlanningQueries != false) : null;
    }

    internal static IReadOnlyList<ScriptedScenarioEvent> Copy(IReadOnlyList<ScriptedScenarioEvent> source)
    {
        if (source is ScenarioEventCatalog catalog)
        {
            if (catalog.MutableDefinitions.Count == 0)
            { RuleMetrics.Count("scenario.catalogReused"); return catalog; }
            RuleMetrics.Count("scenario.catalogMutableCopies", catalog.MutableDefinitions.Count);
            return new ScenarioEventCatalog(catalog.events.Select(ScenarioRules.Copy).ToArray(), catalog);
        }
        RuleMetrics.Count("scenario.catalogCreated");
        return new ScenarioEventCatalog(source.Select(ScenarioRules.Copy).ToArray());
    }

    public int Count => events.Length;
    public ScriptedScenarioEvent this[int index] => events[index];
    public IEnumerator<ScriptedScenarioEvent> GetEnumerator() => ((IEnumerable<ScriptedScenarioEvent>)events).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
