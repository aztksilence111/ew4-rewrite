using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Ew4.Core;

public sealed record ScenarioCondition
{
    public string Type { get; init; } = "always";
    public IReadOnlyList<ScenarioCondition> Conditions { get; init; } = Array.Empty<ScenarioCondition>();
    public string Faction { get; init; } = "@player";
    public string? OtherFaction { get; init; }
    public string? Relation { get; init; }
    public string? Camp { get; init; }
    public string? Unit { get; init; }
    public string? Commander { get; init; }
    public IReadOnlyList<int> Cells { get; init; } = Array.Empty<int>();
    public string? Key { get; init; }
    public string? Profile { get; init; }
    public string? Category { get; init; }
    public string Compare { get; init; } = "ge";
    public long Value { get; init; } = 1;
    public string? Script { get; init; }
    public string? Function { get; init; }
    public string? Node { get; init; }
    public string? Choice { get; init; }
    public string? Result { get; init; }
    public string Scope { get; init; } = "latest";
}

public sealed record ScenarioEffect
{
    public string Type { get; init; } = "state";
    public string Faction { get; init; } = "@player";
    public string? OtherFaction { get; init; }
    public string? Relation { get; init; }
    public string? Camp { get; init; }
    public string? Name { get; init; }
    public string? TemplateFaction { get; init; }
    public string? Country { get; init; }
    public string? UnitVariant { get; init; }
    public IReadOnlyDictionary<string, RecruitmentGrant>? Recruitment { get; init; }
    public string? Flag { get; init; }
    public string? FlagImage { get; init; }
    public string? Color { get; init; }
    public Resources? InitialResources { get; init; }
    public ResourceIncomePatch? Income { get; init; }
    public int? Capital { get; init; }
    public ExtensionVictoryRules? VictoryRules { get; init; }
    public string? Outcome { get; init; }
    public string? Unit { get; init; }
    public IReadOnlyList<int> Cells { get; init; } = Array.Empty<int>();
    public string? Profile { get; init; }
    public string? Commander { get; init; }
    public int? CommanderDefinition { get; init; }
    public ScenarioUnitTemplate? UnitTemplate { get; init; }
    public ScenarioCommanderTemplate? CommanderTemplate { get; init; }
    public int? Health { get; init; }
    public long Experience { get; init; }
    public bool Ready { get; init; }
    public bool Objective { get; init; }
    public string? Disposition { get; init; }
    public string? ExpectedOwner { get; init; }
    public IReadOnlyList<string> ExcludedUnits { get; init; } = Array.Empty<string>();
    public bool IncludeDistricts { get; init; }
    public Resources? Cost { get; init; }
    public string? Key { get; init; }
    public long Value { get; init; }
    public string? Script { get; init; }
    public string? Function { get; init; }
    public string? Scene { get; init; }
    public bool OpeningTurn { get; init; }
}

public sealed record ScenarioEventChoice
{
    public string Id { get; init; } = "ok";
    public string Text { get; init; } = "OK";
    public ScenarioCondition? Condition { get; init; }
    public IReadOnlyList<ScenarioEffect> Effects { get; init; } = Array.Empty<ScenarioEffect>();
}

public sealed record ScenarioPopup
{
    public string Title { get; init; } = "";
    public string Text { get; init; } = "";
    public string? Image { get; init; }
    public string ImageAlt { get; init; } = "";
    public IReadOnlyList<ScenarioEventChoice> Choices { get; init; } = new[] { new ScenarioEventChoice() };
}

public sealed record ScenarioEventRepeat
{
    public int EveryRounds { get; init; } = 1;
    public int StartRound { get; init; } = 1;
    public int? EndRound { get; init; }
    public int? MaxOccurrences { get; init; }
}

public sealed record ScenarioEventProgress(int Occurrences, int LastRound);

public sealed record ScriptedScenarioEvent
{
    public string Id { get; init; } = "";
    public ScenarioCondition Condition { get; init; } = new();
    public IReadOnlyList<ScenarioEffect> Effects { get; init; } = Array.Empty<ScenarioEffect>();
    public ScenarioPopup? Popup { get; init; }
    public ScenarioEventRepeat? Repeat { get; init; }
    public IReadOnlyList<ScenarioEffect> InsufficientResourcesEffects { get; init; } = Array.Empty<ScenarioEffect>();
}

// Conditions are queries; effects run on a copy and commit only after the whole transaction validates.
public static class ScenarioRules
{
    private sealed class FrozenDefinition
    {
        internal IReadOnlyList<ScenarioCondition> Conditions = Array.Empty<ScenarioCondition>();
        internal IReadOnlyList<ScenarioEffect> Effects = Array.Empty<ScenarioEffect>();
        internal IReadOnlyList<ScenarioEffect> MutableEffects = Array.Empty<ScenarioEffect>();
        internal IReadOnlyList<ScenarioCondition> ReferenceConditions = Array.Empty<ScenarioCondition>();
        internal IReadOnlyList<ScenarioEffect> ReferenceEffects = Array.Empty<ScenarioEffect>();
        internal int Validated;
    }
    private static readonly ConditionalWeakTable<ScriptedScenarioEvent, FrozenDefinition> frozen = new();
    private const string PopupPrefix = "scenario.popup/";
    public static string DialogueId(string eventId) => PopupPrefix + eventId;
    public static ScriptedScenarioEvent? Pending(WorldState world) => world.ScenarioEvents
        .FirstOrDefault(e => e.Popup != null && DialogueId(e.Id) == world.PendingDialogue);
    private static string Faction(WorldState world, string selector) => selector == "@player" ? world.ScenarioPlayerFaction!
        : selector == "@active" ? world.ActiveFaction : selector;
    private static bool Owned(WorldState world, int cell, ScenarioCondition c) => world.Cells[cell].Owner is string owner
        && (c.Camp != null ? world.Factions.Single(f => f.Id == owner).Camp == c.Camp : owner == Faction(world, c.Faction));
    public static bool Compare(long actual, string op, long value) => op switch
    {
        "eq" => actual == value, "ne" => actual != value, "gt" => actual > value,
        "ge" => actual >= value, "lt" => actual < value, "le" => actual <= value,
        _ => throw new RuleViolation("scenario.compare", "Unknown comparison: " + op)
    };
    private static RuleScriptResult Script(WorldState world, string file, string function, long value, string ev, IRuleScriptRuntime? scripts)
        => (scripts ?? throw new RuleViolation("scenario.script", "Script runtime is unavailable")).Run(file, function,
            new(ev, null, null, 1, world.Round, value, world.ExtensionState, world,
                world.Factions.Single(f => f.Id == world.ScenarioPlayerFaction).Camp), new Ew4Random(world.RandomState));

    public static bool Match(WorldState world, ScenarioCondition c, IRuleScriptRuntime? scripts = null)
    {
        // Declared reinforcements need not exist until their creation event fires.
        if (c.Type is "money" or "industry" or "food" or "city_count" or "objective_count" or "territory_count"
            or "unit_count" or "kill_count" or "cells_owned" or "faction_defeated" or "faction_camp" or "active_faction"
            or "relation" or "faction_active"
            && (!world.Factions.Any(f => f.Id == Faction(world, c.Faction))
                || c.Type == "relation" && !world.Factions.Any(f => f.Id == Faction(world, c.OtherFaction!)))) return false;
        long Number()
        {
            var faction = world.Factions.Single(f => f.Id == Faction(world, c.Faction));
            switch (c.Type)
            {
                case "round": return world.Round;
                case "money": return faction.Resources.Money;
                case "industry": return faction.Resources.Industry;
                case "food": return faction.Resources.Food;
                case "city_count": return world.Cells is FrozenWorldCells sites
                    ? (c.Camp == null ? sites.BuildingsOwnedBy(faction.Id) : sites.BuildingCells)
                        .Count(i => world.Cells[i].BuildingKind == "city" && Owned(world, i, c))
                    : world.Cells.Select((cell, i) => (cell, i)).Count(p => p.cell.BuildingKind == "city" && Owned(world, p.i, c));
                case "objective_count": return world.Cells.Select((cell, i) => (cell, i)).Count(p => p.cell.Objective && Owned(world, p.i, c));
                case "territory_count": return world.Cells is FrozenWorldCells territory && c.Camp == null
                    ? (territory.OwnedCells.GetValueOrDefault(faction.Id) ?? []).Count(i => world.Cells[i].Terrain.CanTraverse())
                    : Enumerable.Range(0, world.Cells.Count).Count(i => world.Cells[i].Terrain.CanTraverse() && Owned(world, i, c));
                case "unit_count": return (c.Camp == null ? FrozenWorldUnits.OwnedBy(world.Units, faction.Id) : world.Units)
                    .Count(u => (c.Camp == null || world.Factions.Single(f => f.Id == u.Owner).Camp == c.Camp)
                    && (c.Profile == null || c.Profile == u.Combatant.Profile.Id) && (c.Category == null || UnitTypes.Has(u.Combatant.Profile, c.Category)));
                case "kill_count": return c.Key == null ? faction.Kills.Values.Sum() : faction.Kills.TryGetValue(c.Key, out long kills) ? kills : 0;
                case "unit_health": return (world.Units is FrozenWorldUnits ? FrozenWorldUnits.Find(world.Units, c.Unit)
                    : world.Units.SingleOrDefault(u => u.Id == c.Unit))?.Combatant.Health ?? 0;
                case "building_level": return world.Cells[c.Cells[0]].BuildingLevel;
                case "state": return world.ExtensionState.TryGetValue(c.Key!, out long value) ? value : 0;
                default: throw new RuleViolation("scenario.condition", "Unknown condition: " + c.Type);
            }
        }
        switch (c.Type)
        {
            case "story_started": case "story_completed": case "story_choice": case "story_result": case "story_count": return StoryPlayback.Match(world, c);
            case "always": return true;
            case "faction_exists": return world.Factions.Any(f => f.Id == Faction(world, c.Faction));
            case "faction_active": return world.Factions.Any(f => f.Id == Faction(world, c.Faction) && !f.Defeated);
            case "all": return c.Conditions.All(v => Match(world, v, scripts));
            case "any": return c.Conditions.Any(v => Match(world, v, scripts));
            case "not": return !Match(world, c.Conditions[0], scripts);
            case "cells_owned": return c.Cells.All(i => Owned(world, i, c));
            case "unit_at": return world.Units is FrozenWorldUnits ? FrozenWorldUnits.Find(world.Units, c.Unit) is { } located && c.Cells.Contains(located.Cell)
                : world.Units.Any(u => u.Id == c.Unit && c.Cells.Contains(u.Cell));
            case "unit_alive": return world.Units is FrozenWorldUnits ? FrozenWorldUnits.Find(world.Units, c.Unit) != null : world.Units.Any(u => u.Id == c.Unit);
            case "unit_destroyed": return world.DestroyedScenarioUnits.Contains(c.Unit!);
            case "unit_removed": return world.RetiredScenarioUnits.Contains(c.Unit!);
            case "commander_alive": return world.Units.Any(u => u.CommanderId == c.Commander);
            case "commander_available": return world.Commanders.Any(k => k.Id == c.Commander && !k.Withdrawn)
                && world.Units.All(u => u.CommanderId != c.Commander);
            case "commander_withdrawn": return world.Commanders.Any(k => k.Id == c.Commander && k.Withdrawn)
                && !world.DeadScenarioCommanders.Contains(c.Commander!);
            case "commander_dead": return world.DeadScenarioCommanders.Contains(c.Commander!);
            case "faction_defeated": return world.Factions.Single(f => f.Id == Faction(world, c.Faction)).Defeated;
            case "faction_camp": return world.Factions.Single(f => f.Id == Faction(world, c.Faction)).Camp == c.Camp;
            case "active_faction": return world.ActiveFaction == Faction(world, c.Faction);
            case "player_faction": return world.ScenarioPlayerFaction == Faction(world, c.Faction);
            case "relation": return WorldDiplomacy.Relation(world, Faction(world, c.Faction), Faction(world, c.OtherFaction!)) == c.Relation;
            case "event_count": return Compare(world.ScenarioEventProgress.TryGetValue(c.Key!, out var progress) ? progress.Occurrences
                : world.TriggeredScenarioEvents.Contains(c.Key!) ? 1 : 0, c.Compare, c.Value);
            case "event_completed": return !StoryPlayback.EventPending(world, c.Key!) && world.TriggeredScenarioEvents.Contains(c.Key!) && (world.ScenarioEvents.Single(e => e.Id == c.Key).Popup == null
                || world.ScenarioChoices.ContainsKey(c.Key!));
            case "script": return (scripts ?? throw new RuleViolation("scenario.script", "Script runtime is unavailable"))
                .TestScenarioCondition(c.Script!, c.Function!, c.Value, world,
                    world.Factions.Single(faction => faction.Id == world.ScenarioPlayerFaction).Camp);
            default: return Compare(Number(), c.Compare, c.Value);
        }
    }

    public static WorldChange Evaluate(WorldState state, IRuleScriptRuntime? scripts = null)
    {
        using var timing = RuleMetrics.Measure("scenario.evaluate");
        using var attribution = RuleMetrics.Attribute("scenario");
        if (state.ScenarioEvents.Count == 0 || state.PendingDialogue != null || state.Phase == TurnPhase.Finished) return new(state, Array.Empty<WorldNotice>());
        if (state.ScenarioEvents is ScenarioEventCatalog completed && (scripts == null || scripts.SupportsPlanningQueries)
            && completed.EvaluationCandidates(state).Count == 0)
        {
            // The catalog proves only the absence of a due event. Public callers
            // still receive the same world-validation contract as the full loop.
            state.Validate();
            RuleMetrics.Count("scenario.emptyEvaluationReuse");
            return new(state, Array.Empty<WorldNotice>());
        }
        var next = state;
        var notices = new List<WorldNotice>();
        var blocked = new HashSet<string>(StringComparer.Ordinal);
        // Recheck chains, but a recurring event can only fire once in each eligible whole round.
        for (int step = 0; step < state.ScenarioEvents.Count; step++)
        {
            var candidates = next.ScenarioEvents is ScenarioEventCatalog catalog && (scripts == null || scripts.SupportsPlanningQueries)
                ? catalog.EvaluationCandidates(next) : next.ScenarioEvents;
            var ev = candidates.FirstOrDefault(e => !blocked.Contains(e.Id) && Due(next, e)
                && (IsFrozenDefinition(e) && (scripts == null || scripts.SupportsPlanningQueries)
                    ? MatchOwned(next, e.Condition, scripts) : Match(next, e.Condition, scripts)));
            if (ev == null) break;
            var beforeEvent = next;
            int beforeNotices = notices.Count;
            if (!next.TriggeredScenarioEvents.Contains(ev.Id))
                next = next with { TriggeredScenarioEvents = PlanningScope.FrozenSnapshots
                    ? FrozenEventIds.Add(next.TriggeredScenarioEvents, ev.Id) : next.TriggeredScenarioEvents.Append(ev.Id).ToArray() };
            if (ev.Repeat != null)
            {
                var progress = next.ScenarioEventProgress.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                progress[ev.Id] = new(checked((progress.TryGetValue(ev.Id, out var old) ? old.Occurrences : 0) + 1), next.Round);
                next = next with { ScenarioEventProgress = progress };
            }
            notices.Add(new("scenario.triggered", ev.Id));
            if (ev.Popup != null)
            {
                var choices = next.ScenarioChoices.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                choices.Remove(ev.Id);
                next = next with { ScenarioChoices = choices };
                if (!ev.Popup.Choices.Any(c => c.Condition == null || Match(next, c.Condition, scripts)))
                    throw new RuleViolation("scenario.choices", "Popup has no available choice: " + ev.Id);
                next = next with { PendingDialogue = DialogueId(ev.Id) };
                break;
            }
            try { next = ApplyEvent(next, ev, ev.Effects, scripts, notices); }
            catch (RuleViolation error) when (error.Code == "scenario.army_blocked")
            {
                next = beforeEvent; notices.RemoveRange(beforeNotices, notices.Count - beforeNotices);
                blocked.Add(ev.Id); continue;
            }
            if (next.PendingDialogue != null || next.Phase == TurnPhase.Finished) break;
        }
        if (notices.Count > 0) next = next with { Revision = checked(next.Revision + 1) };
        next.Validate();
        return new(next, notices);
    }

    private static bool MatchOwned(WorldState world, ScenarioCondition condition, IRuleScriptRuntime? scripts)
    {
        if (RoundPlanningContext.Current is not { } context) return Match(world, condition, scripts);
        // Preserve left-to-right short circuit, including opaque script calls.
        return condition.Type switch {
            "all" => condition.Conditions.All(c => MatchOwned(world, c, scripts)),
            "any" => condition.Conditions.Any(c => MatchOwned(world, c, scripts)),
            "not" => !MatchOwned(world, condition.Conditions[0], scripts),
            _ => context.ScenarioConditions.Match(world, condition, () => Match(world, condition, scripts))
        };
    }

    public static WorldChange Choose(WorldState state, long revision, string eventId, string choiceId, IRuleScriptRuntime? scripts = null)
    {
        state.Validate();
        if (state.Revision != revision) throw new RuleViolation("action.stale", "Stale event choice");
        var ev = Pending(state);
        if (ev == null || ev.Id != eventId || state.ScenarioChoices.ContainsKey(eventId))
            throw new RuleViolation("scenario.choice", "No matching pending event");
        var choice = ev.Popup!.Choices.SingleOrDefault(c => c.Id == choiceId);
        if (choice == null || choice.Condition != null && !Match(state, choice.Condition, scripts))
            throw new RuleViolation("scenario.choice", "Unknown or unavailable choice");
        var choices = state.ScenarioChoices.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        choices.Add(eventId, choiceId);
        var next = state.Copy() with { PendingDialogue = state.QueuedDialogues.FirstOrDefault(), QueuedDialogues = state.QueuedDialogues.Skip(1).ToArray(),
            ScenarioChoices = choices, Revision = checked(state.Revision + 1) };
        var notices = new List<WorldNotice> { new("scenario.choice", eventId + "/" + choiceId) };
        try { next = ApplyEvent(next, ev, ev.Effects.Concat(choice.Effects), scripts, notices); }
        catch (RuleViolation error) when (error.Code == "scenario.army_blocked")
        { return new(state, new[] { new WorldNotice("scenario.army_blocked", ev.Id) }); }
        var chained = Evaluate(next, scripts);
        return new(chained.State, notices.Concat(chained.Notices).ToArray());
    }

    private static bool Due(WorldState world, ScriptedScenarioEvent ev)
    {
        if (ev.Repeat is not ScenarioEventRepeat repeat) return !world.TriggeredScenarioEvents.Contains(ev.Id);
        return world.Round >= repeat.StartRound && (!repeat.EndRound.HasValue || world.Round <= repeat.EndRound.Value)
            && (world.Round - repeat.StartRound) % repeat.EveryRounds == 0
            && (!world.ScenarioEventProgress.TryGetValue(ev.Id, out var progress)
                || progress.LastRound < world.Round && (!repeat.MaxOccurrences.HasValue || progress.Occurrences < repeat.MaxOccurrences.Value));
    }

    // A movement does not advance the round or reset event occurrence progress.
    // A fully owned catalog with no due event cannot spawn/relocate a combatant
    // during a private movement projection, regardless of condition scripts.
    internal static bool NoDueCandidateEvents(WorldState world) => world.ScenarioEvents.Count == 0
        || world.ScenarioEvents is ScenarioEventCatalog catalog && catalog.MutableDefinitions.Count == 0
            && !catalog.EvaluationCandidates(world).Any(ev => Due(world, ev));

    private static WorldState ApplyEvent(WorldState state, ScriptedScenarioEvent ev, IEnumerable<ScenarioEffect> effects,
        IRuleScriptRuntime? scripts, List<WorldNotice> notices)
    {
        var committed = new List<WorldNotice>();
        WorldState next;
        try { next = Apply(state, effects, scripts, committed, ev.Id); }
        catch (RuleViolation error) when (error.Code == "scenario.resources" && ev.InsufficientResourcesEffects.Count > 0)
        {
            committed.Clear();
            next = Apply(state, ev.InsufficientResourcesEffects, scripts, committed, ev.Id);
            committed.Add(new("scenario.insufficient_resources", ev.Id));
        }
        notices.AddRange(committed);
        return next;
    }

    public static WorldState ApplyStoryEffects(WorldState state, IEnumerable<ScenarioEffect> effects, IRuleScriptRuntime? scripts,
        List<WorldNotice> notices, string? sourceEvent = null) => Apply(state, effects, scripts, notices, sourceEvent);
    private static WorldState Apply(WorldState state, IEnumerable<ScenarioEffect> effects, IRuleScriptRuntime? scripts, List<WorldNotice> notices, string? sourceEvent = null)
    {
        var next = state;
        var sequence = effects.ToArray();
        var removedOwners = new HashSet<string>(StringComparer.Ordinal);
        for (int effectIndex = 0; effectIndex < sequence.Length; effectIndex++)
        {
            var e = ScenarioArmies.Resolve(next, sequence[effectIndex], sourceEvent);
            if (e.Type == "play_story")
            {
                next = ScenarioArmies.Settle(next, removedOwners, notices);
                return StoryPlayback.Enqueue(next, e.Key!, e.Scene!, sourceEvent: sourceEvent, continuation: sequence.Skip(effectIndex + 1).ToArray());
            }
            string owner = Faction(next, e.Faction);
            if (e.ExpectedOwner != null) e = e with { ExpectedOwner = Faction(next, e.ExpectedOwner) };
            if (e.Type != "faction_create" && !next.Factions.Any(f => f.Id == owner))
                throw new RuleViolation("scenario.faction_missing", "Create the faction before applying effects: " + owner);
            long value = e.Value;
            if (e.Script != null)
            {
                double raw = Script(next, e.Script, e.Function!, e.Value, "scenario.effect", scripts).Value;
                if (double.IsNaN(raw) || double.IsInfinity(raw) || raw != Math.Truncate(raw) || Math.Abs(raw) > 9_007_199_254_740_991d)
                    throw new RuleViolation("scenario.value", "Effect script must return an exact integer");
                value = checked((long)raw);
            }
            switch (e.Type)
            {
                case "faction_create": next = ScenarioFactions.Create(next, e); notices.Add(new("faction.created", owner)); break;
                case "faction_revive": next = ScenarioFactions.Revive(next, owner); notices.Add(new("faction.revived", owner)); break;
                case "faction_identity": next = ScenarioFactions.Identity(next, owner, e); notices.Add(new("faction.identity", owner)); break;
                case "faction_merge": next = ScenarioFactions.Merge(next, owner, Faction(next, e.OtherFaction!)); notices.Add(new("faction.merged", owner)); break;
                case "territory_handover": next = ScenarioFactions.HandoverTerritory(next, owner, e); break;
                case "unit_successor": next = ScenarioArmies.Successor(next, owner, e, notices); break;
                case "unit_behavior":
                    var behaviorUnit = next.Units.Single(u => u.Id == e.Unit);
                    if (behaviorUnit.Owner != owner) throw new RuleViolation("scenario.army_owner", "Behavior target belongs to another faction");
                    string behavior = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    next = next with { Units = next.Units.Select(u => u.Id == e.Unit ? u with { Behavior = behavior, RestoreBehavior = behavior, BehaviorExpiry = null } : u).ToArray() }; break;
                case "faction_income": case "site_income": case "site_income_default":
                    next = ScenarioEconomy.Apply(next, owner, e); break;
                case "faction_homeland": case "faction_core": next = DemandDiplomacy.SetHomeland(next, owner, e.Cells); notices.Add(new("faction.homeland", owner)); break;
                case "core_add": case "core_remove": next = DemandDiplomacy.ChangeCores(next, owner, e.Cells, e.Type); notices.Add(new("faction.cores", owner)); break;
                case "faction_capital": next = CapitalTreasury.SetCapital(next, owner, e.Cells[0]); notices.Add(new("faction.capital", owner)); break;
                case "surrender_modifier": case "loot_modifier":
                    next = DemandDiplomacy.SetPair(next, owner, Faction(next, e.OtherFaction!), checked((int)value), e.Type == "loot_modifier"); break;
                case "surrender_cost_modifier": next = DemandDiplomacy.SetPurchasePair(next, owner, Faction(next, e.OtherFaction!), checked((int)value)); break;
                case "faction_surrender":
                    var surrender = WorldEvents.Surrender(next, owner, Faction(next, e.OtherFaction!));
                    next = surrender.State; notices.AddRange(surrender.Notices); break;
                case "player_control":
                    next = ScenarioFactions.Control(next, owner, e.OpeningTurn); notices.Add(new("scenario.player_changed", owner)); break;
                case "victory_rules": next = next with { ScenarioVictory = ExtensionVictory.Copy(e.VictoryRules!) }; break;
                case "victory_default": next = next with { ScenarioVictory = null }; break;
                case "ending":
                    if (next.LocalMultiplayer != null)
                    {
                        if (e.Outcome == "victory")
                        {
                            next = LocalMultiplayerGame.Finish(next, owner);
                            if (next.LocalMultiplayer!.WinnerFaction == owner) next = next with { ScenarioEnding = e.Key };
                        }
                        break;
                    }
                    next = next with { ScenarioEnding = e.Key, Outcome = e.Outcome == "victory" ? BattleOutcome.Victory : BattleOutcome.Defeat,
                        Phase = TurnPhase.Finished }; break;
                case "relation": next = WorldDiplomacy.Set(next, owner, Faction(next, e.OtherFaction!), e.Relation!); break;
                case "money": case "industry": case "food": case "set_money": case "set_industry": case "set_food":
                    next = next with { Factions = next.Factions.Select(f =>
                    {
                        if (f.Id != owner) return f;
                        long Change(string key, long old) => e.Type == "set_" + key ? value : e.Type == key ? checked(old + value) : old;
                        var resources = new Resources(Change("money", f.Resources.Money), Change("industry", f.Resources.Industry), Change("food", f.Resources.Food));
                        if (resources.Money < 0 || resources.Industry < 0 || resources.Food < 0) throw new RuleViolation("scenario.resources", "Event would overdraw resources");
                        return f with { Resources = resources };
                    }).ToArray() }; break;
                case "camp":
                    next = next with { Factions = next.Factions.Select(f => f.Id == owner ? f with { Camp = e.Camp! } : f).ToArray() }; break;
                case "cells_owner":
                    var selectedCells = e.Unit == null ? e.Cells : e.Cells.Append(next.Units.Single(u => u.Id == e.Unit).Cell).ToArray();
                    if (e.IncludeDistricts && next.Jurisdictions is {} districts)
                    {
                        var centers = selectedCells.Select(i => districts.CellCenters[i]).Where(i => i >= 0).ToHashSet();
                        selectedCells = selectedCells.Concat(Enumerable.Range(0, next.Cells.Count).Where(i => centers.Contains(districts.CellCenters[i]))).Distinct().ToArray();
                    }
                    var transferCells = selectedCells.Where(i => e.ExpectedOwner == null || next.Cells[i].Owner == e.ExpectedOwner).ToHashSet();
                    if (e.ExpectedOwner != null)
                        transferCells.ExceptWith(WorldUnitLayers.Surface(next).Where(u => !WorldDiplomacy.Allied(next, u.Owner, owner)).Select(u => u.Cell));
                    if (WorldUnitLayers.Surface(next).Any(u => transferCells.Contains(u.Cell) && !WorldDiplomacy.Allied(next, u.Owner, owner)))
                        throw new RuleViolation("scenario.occupants", "Transfer occupants first before changing hostile territory");
                    next = CommandOrders.SitesChanged(next, next with { Cells = next.Cells.Select((c, i) => transferCells.Contains(i) ? c with { Owner = owner } : c).ToArray() }); break;
                case "units_owner":
                    if (!next.Factions.Any(f => f.Id == e.ExpectedOwner))
                        throw new RuleViolation("scenario.faction_missing", "Army source faction does not exist");
                    var armyCells = e.Cells.ToHashSet();
                    var excludedUnits = e.ExcludedUnits.ToHashSet(StringComparer.Ordinal);
                    var received = next.Units.Where(u => u.Owner == e.ExpectedOwner && armyCells.Contains(u.Cell) && !excludedUnits.Contains(u.Id)).ToArray();
                    if (received.Length == 0) break;
                    var receivedIds = received.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
                    var receivedCommanders = received.Where(u => u.CommanderId != null).Select(u => u.CommanderId!).ToHashSet(StringComparer.Ordinal);
                    next = next with {
                        Units = next.Units.Select(u => receivedIds.Contains(u.Id) ? u with { Owner = owner } : u).ToArray(),
                        Commanders = next.Commanders.Select(c => receivedCommanders.Contains(c.Id) ? c with { Owner = owner } : c).ToArray()
                    }; break;
                case "unit_owner":
                    var unit = next.Units.Single(u => u.Id == e.Unit);
                    if (e.ExpectedOwner != null && unit.Owner != e.ExpectedOwner)
                        throw new RuleViolation("scenario.army_owner", "Army no longer belongs to its expected source faction");
                    next = next with { Units = next.Units.Select(u => u.Id == e.Unit ? u with { Owner = owner } : u).ToArray(),
                        Commanders = next.Commanders.Select(c => c.Id == unit.CommanderId ? c with { Owner = owner } : c).ToArray() }; break;
                case "unit_spawn": case "unit_remove": case "commander_assign": case "commander_detach":
                    if (e.Type == "unit_remove") removedOwners.Add(owner);
                    next = ScenarioArmies.Apply(next, e, owner, notices); break;
                case "morale":
                    var amount = checked((int)value);
                    if (amount < -3 || amount > 1) throw new RuleViolation("scenario.value", "Morale must be between -3 and 1");
                    next = next with { Units = next.Units.Select(u => u.Owner != owner ? u : u with {
                        Morale = MoraleState.Set(amount, u.Combatant.Has(Ew4Combat.Skill(3))),
                        Combatant = u.Combatant with { Morale = MoraleState.Set(amount, u.Combatant.Has(Ew4Combat.Skill(3))).Effective } }).ToArray() }; break;
                case "environment":
                    if (value < 0 || value > int.MaxValue) throw new RuleViolation("scenario.value", "Environment must be a nonnegative integer");
                    next = next with { Cells = next.Cells.Select((c, i) => e.Cells.Contains(i) ? c with { Environment = checked((int)value) } : c).ToArray() }; break;
                case "environment_spread": foreach (int cell in e.Cells) next = WorldEvents.Spread(next, cell); break;
                case "heal":
                    if (value < 0) throw new RuleViolation("scenario.value", "Healing must be nonnegative");
                    next = next with { Units = next.Units.Select(u => u.Id == e.Unit ? u with { Combatant = u.Combatant with {
                        Health = checked((int)Math.Min(u.Combatant.MaximumHealth, checked(u.Combatant.Health + value))) } } : u).ToArray() }; break;
                case "destroy_unit":
                    if (next.Units.Any(u => u.Id == e.Unit))
                    { var death = WorldDeaths.Remove(next, e.Unit!); next = death.State; notices.AddRange(death.Notices); } break;
                case "state": case "add_state":
                    var counters = next.ExtensionState.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                    counters[e.Key!] = e.Type == "state" ? value : checked((counters.TryGetValue(e.Key!, out long old) ? old : 0) + value);
                    next = next with { ExtensionState = counters }; break;
                case "victory": case "defeat":
                    if (next.LocalMultiplayer != null)
                    {
                        if (e.Type == "victory") next = LocalMultiplayerGame.Finish(next, owner);
                        break;
                    }
                    next = next with { Outcome = e.Type == "victory" ? BattleOutcome.Victory : BattleOutcome.Defeat, Phase = TurnPhase.Finished }; break;
                default: throw new RuleViolation("scenario.effect", "Unknown effect: " + e.Type);
            }
        }
        next = ScenarioArmies.Settle(next, removedOwners, notices);
        next.Validate();
        return next;
    }

    public static IEnumerable<ScenarioCondition> Conditions(ScriptedScenarioEvent ev) => frozen.TryGetValue(ev, out var definition)
        && Volatile.Read(ref definition.Validated) != 0 ? definition.Conditions : UncachedConditions(ev);
    private static IEnumerable<ScenarioCondition> UncachedConditions(ScriptedScenarioEvent ev) => Walk(ev.Condition)
        .Concat(ev.Popup?.Choices.Where(c => c.Condition != null).SelectMany(c => Walk(c.Condition!)) ?? Enumerable.Empty<ScenarioCondition>());
    private static IEnumerable<ScenarioCondition> Walk(ScenarioCondition root)
    {
        var pending = new Stack<(ScenarioCondition Item, int Depth)>(); pending.Push((root, 0));
        int count = 0;
        while (pending.Count > 0)
        {
            var (item, depth) = pending.Pop();
            if (item == null || item.Conditions == null || depth > 12 || ++count > 1024) throw new RuleViolation("scenario.condition", "Invalid or excessive condition tree");
            yield return item;
            foreach (var child in item.Conditions) pending.Push((child, depth + 1));
        }
    }
    public static IEnumerable<ScenarioEffect> Effects(ScriptedScenarioEvent ev) => frozen.TryGetValue(ev, out var definition)
        && Volatile.Read(ref definition.Validated) != 0 ? definition.Effects : UncachedEffects(ev);
    private static IEnumerable<ScenarioEffect> UncachedEffects(ScriptedScenarioEvent ev) => ev.Effects.Concat(ev.InsufficientResourcesEffects)
        .Concat(ev.Popup?.Choices.SelectMany(c => c.Effects) ?? Enumerable.Empty<ScenarioEffect>());

    private static bool WorldFaction(string id) => id is not ("@player" or "@active");
    private static bool NeedsReference(ScenarioCondition c) => WorldFaction(c.Faction)
        || c.OtherFaction != null && WorldFaction(c.OtherFaction) || c.Cells.Count != 0;
    private static bool NeedsReference(ScenarioEffect e) => WorldFaction(e.Faction) || e.OtherFaction != null
        || e.ExpectedOwner != null && WorldFaction(e.ExpectedOwner) || e.Cells.Count != 0 || e.Capital != null || e.VictoryRules != null;
    private static void PrepareDefinition(FrozenDefinition definition, ScriptedScenarioEvent ev)
    {
        definition.Conditions = Array.AsReadOnly(UncachedConditions(ev).ToArray());
        definition.Effects = Array.AsReadOnly(UncachedEffects(ev).ToArray());
        definition.ReferenceConditions = Array.AsReadOnly(definition.Conditions.Where(NeedsReference).ToArray());
        definition.ReferenceEffects = Array.AsReadOnly(definition.Effects.Where(NeedsReference).ToArray());
    }
    private static IEnumerable<ScenarioCondition> ReferenceConditions(ScriptedScenarioEvent ev, bool initial)
    {
        if (!initial && frozen.TryGetValue(ev, out var definition) && Volatile.Read(ref definition.Validated) != 0)
            return definition.ReferenceConditions;
        return Conditions(ev);
    }
    private static IEnumerable<ScenarioEffect> ReferenceEffects(ScriptedScenarioEvent ev, bool initial)
    {
        if (!initial && frozen.TryGetValue(ev, out var definition) && Volatile.Read(ref definition.Validated) != 0)
            return definition.ReferenceEffects;
        return Effects(ev);
    }
    internal static bool NeedsWorldReferences(ScriptedScenarioEvent ev) => ev.Repeat != null || ev.Popup != null
        || !frozen.TryGetValue(ev, out var definition) || Volatile.Read(ref definition.Validated) == 0
        || definition.ReferenceConditions.Count != 0 || definition.ReferenceEffects.Count != 0;
    public static void ValidateDefinitions(IReadOnlyList<ScriptedScenarioEvent> events)
    {
        ScenarioEventCatalog? containingCatalog = null;
        if (events is ScenarioEventCatalog catalog)
        {
            containingCatalog = catalog;
            RuleMetrics.Count("scenario.catalogDefinitionHits", catalog.Count - catalog.MutableDefinitions.Count);
            events = catalog.MutableDefinitions;
        }
        if (events == null || events.Count > 1024 || events.Any(e => e == null || string.IsNullOrWhiteSpace(e.Id) || e.Id.Length > 128
            || e.Effects == null || e.InsufficientResourcesEffects == null
            || e.Repeat != null && (e.Repeat.EveryRounds < 1 || e.Repeat.StartRound < 1 || e.Repeat.EndRound < e.Repeat.StartRound || e.Repeat.MaxOccurrences < 1)
            || e.Popup != null && (e.Popup.Text == null || e.Popup.Title == null || e.Popup.ImageAlt == null || e.Popup.Choices == null
                || e.Popup.Image != null && (!e.Popup.Image.StartsWith("rewrite/", StringComparison.Ordinal) || !e.Popup.Image.EndsWith(".png", StringComparison.Ordinal)
                    || e.Popup.Image.Length >= 240 || e.Popup.Image.Contains('\\') || e.Popup.Image.Contains(':') || e.Popup.Image.Any(c => c < 32)
                    || e.Popup.Image.Split('/').Any(p => p.Length == 0 || p is "." or ".."))
                || e.Popup.Choices.Count == 0 || e.Popup.Choices.Any(c => c == null || string.IsNullOrWhiteSpace(c.Id) || string.IsNullOrWhiteSpace(c.Text) || c.Effects == null)
                || e.Popup.Choices.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != e.Popup.Choices.Count))
            || events.Select(e => e.Id).Distinct(StringComparer.Ordinal).Count() != events.Count)
            throw new RuleViolation("scenario.definition", "Invalid event identity, effects or popup choices");
        var eventIds = containingCatalog == null ? events.Select(e => e.Id).ToHashSet(StringComparer.Ordinal) : null;
        bool KnownEvent(string id) => containingCatalog?.ContainsEvent(id) ?? eventIds!.Contains(id);
        foreach (var ev in events)
        {
            frozen.TryGetValue(ev, out var definition);
            if (definition != null && Volatile.Read(ref definition.Validated) != 0)
            {
                // Event references depend on the containing list, which can change
                // independently of this immutable definition. Always recheck them.
                foreach (var c in definition.Conditions)
                    if (c.Type is "event_completed" or "event_count" && !KnownEvent(c.Key!))
                        throw new RuleViolation("scenario.condition", "Invalid condition in " + ev.Id);
                foreach (var effect in definition.MutableEffects) ValidateMutablePayload(effect, ev.Id);
                RuleMetrics.Count("scenario.frozenDefinitionHits");
                if (definition.MutableEffects.Count != 0) RuleMetrics.Count("scenario.partialDefinitionHits");
                continue;
            }
            foreach (var c in Conditions(ev))
            {
                if (c.Type is not ("always" or "all" or "any" or "not" or "round" or "money" or "industry" or "food" or "city_count" or "objective_count"
                    or "territory_count" or "unit_count" or "kill_count" or "unit_health" or "building_level" or "state" or "cells_owned" or "unit_at"
                    or "unit_alive" or "unit_destroyed" or "unit_removed" or "commander_alive" or "commander_dead" or "commander_available" or "commander_withdrawn" or "faction_defeated" or "faction_exists" or "faction_active" or "faction_camp" or "active_faction" or "player_faction" or "event_completed" or "event_count" or "relation" or "script"
                    or "story_started" or "story_completed" or "story_choice" or "story_result" or "story_count")
                    || c.Cells == null || c.Compare is not ("eq" or "ne" or "gt" or "ge" or "lt" or "le") || string.IsNullOrWhiteSpace(c.Faction)
                    || c.Type is "all" or "any" && c.Conditions.Count == 0 || c.Type == "not" && c.Conditions.Count != 1
                    || c.Type is "cells_owned" or "unit_at" or "building_level" && c.Cells.Count == 0
                    || c.Type is "unit_at" or "unit_alive" or "unit_destroyed" or "unit_removed" or "unit_health" && string.IsNullOrWhiteSpace(c.Unit)
                    || c.Type is "commander_alive" or "commander_dead" or "commander_available" or "commander_withdrawn" && string.IsNullOrWhiteSpace(c.Commander)
                    || c.Type is "state" or "event_completed" or "event_count" && string.IsNullOrWhiteSpace(c.Key)
                    || c.Type is "event_completed" or "event_count" && !KnownEvent(c.Key!)
                    || c.Type.StartsWith("story_", StringComparison.Ordinal) && (string.IsNullOrWhiteSpace(c.Key) || c.Scope is not ("latest" or "any")
                        || c.Type == "story_choice" && (string.IsNullOrWhiteSpace(c.Node) || string.IsNullOrWhiteSpace(c.Choice))
                        || c.Type == "story_result" && string.IsNullOrWhiteSpace(c.Result))
                    || c.Type == "relation" && (string.IsNullOrWhiteSpace(c.OtherFaction) || c.Relation is not ("allied" or "neutral" or "hostile"))
                    || c.Camp != null && string.IsNullOrWhiteSpace(c.Camp) || c.Type == "faction_camp" && c.Camp == null
                    || c.Type != "script" && (c.Script != null || c.Function != null))
                    throw new RuleViolation("scenario.condition", "Invalid condition in " + ev.Id);
                Handler(c.Script, c.Function, c.Type == "script");
            }
            foreach (var e in Effects(ev))
            {
                if (e == null || e.Cells == null || e.ExcludedUnits == null || string.IsNullOrWhiteSpace(e.Faction)
                    || e.Type is not ("money" or "industry" or "food" or "set_money" or "set_industry" or "set_food" or "camp" or "cells_owner"
                        or "unit_owner" or "units_owner" or "morale" or "environment" or "environment_spread" or "heal" or "destroy_unit" or "state" or "add_state" or "victory" or "defeat" or "relation" or "faction_create" or "faction_revive" or "faction_identity" or "faction_homeland"
                        or "faction_core" or "core_add" or "core_remove" or "faction_capital" or "surrender_modifier" or "loot_modifier" or "faction_surrender" or "faction_merge" or "unit_successor" or "surrender_cost_modifier" or "unit_behavior" or "territory_handover"
                        or "player_control" or "victory_rules" or "victory_default" or "ending" or "play_story"
                        or "unit_spawn" or "unit_remove" or "commander_assign" or "commander_detach"
                        or "faction_income" or "site_income" or "site_income_default")
                    || e.Type is "faction_income" or "site_income" && e.Income == null
                    || e.Type == "units_owner" && (string.IsNullOrWhiteSpace(e.ExpectedOwner) || e.Unit != null || e.Script != null
                        || e.Cells.Count == 0 || e.Cells.Distinct().Count() != e.Cells.Count)
                    || e.ExcludedUnits.Count > 0 && (e.Type != "units_owner" || e.ExcludedUnits.Distinct(StringComparer.Ordinal).Count() != e.ExcludedUnits.Count
                        || e.ExcludedUnits.Any(id => !StoryValidation.Id(id)))
                    || e.IncludeDistricts && e.Type != "cells_owner"
                    || e.Type is not ("faction_income" or "site_income" or "faction_create") && e.Income != null
                    || e.Type is "faction_income" or "site_income" or "site_income_default" && e.Script != null
                    || e.Type is "site_income" or "site_income_default" && (e.Cells.Count == 0 || e.Cells.Distinct().Count() != e.Cells.Count)
                    || e.Type == "play_story" && (!StoryValidation.Id(e.Key) || !StoryValidation.Id(e.Scene) || e.Script != null)
                    || e.Type != "play_story" && e.Scene != null
                    || e.OpeningTurn && e.Type != "player_control"
                    || (e.Type == "victory_rules") != (e.VictoryRules != null)
                    || e.Type is "player_control" or "victory_rules" or "victory_default" or "ending" && e.Script != null
                    || e.Type == "ending" && (string.IsNullOrWhiteSpace(e.Key) || e.Key.Length > 128 || e.Key.Any(char.IsControl)
                        || e.Outcome is not ("victory" or "defeat"))
                    || e.Type != "ending" && e.Outcome != null
                    || e.Type == "faction_create" && (e.Faction.StartsWith("@", StringComparison.Ordinal) || e.Faction.Length > 128
                        || !ScenarioFactions.Code(e.Faction)
                        || string.IsNullOrWhiteSpace(e.Name) || e.Name.Length > 128 || string.IsNullOrWhiteSpace(e.Camp) || e.Camp.Length > 128
                        || e.TemplateFaction != null && (string.IsNullOrWhiteSpace(e.TemplateFaction) || e.TemplateFaction == "@active")
                        || e.TemplateFaction == null && (e.Flag == null && e.FlagImage == null || e.Color == null) || e.Script != null)
                    || e.Type == "faction_identity" && (e.Name == null && e.Flag == null && e.FlagImage == null && e.Color == null || e.Script != null)
                    || e.Type is "faction_homeland" or "faction_core" or "core_add" or "core_remove" && (e.Script != null || e.Cells.Distinct().Count() != e.Cells.Count)
                    || e.Type == "faction_capital" && (e.Script != null || e.Cells.Count != 1)
                    || e.Type is "surrender_modifier" or "loot_modifier" && (string.IsNullOrWhiteSpace(e.OtherFaction) || e.Script != null || e.Value < -100 || e.Value > 100)
                    || e.Type == "faction_surrender" && (string.IsNullOrWhiteSpace(e.OtherFaction) || e.Script != null)
                    || e.Type == "faction_merge" && (string.IsNullOrWhiteSpace(e.OtherFaction) || e.Script != null || e.Faction == e.OtherFaction)
                    || e.Type == "unit_successor" && (string.IsNullOrWhiteSpace(e.Unit) || !StoryValidation.Id(e.Key) || e.Unit == e.Key || e.Script != null)
                    || e.Type == "unit_behavior" && (string.IsNullOrWhiteSpace(e.Unit) || e.Value < 0 || e.Value > 3 || e.Script != null)
                    || e.Type == "territory_handover" && (e.Cells.Count == 0 || e.Cells.Distinct().Count() != e.Cells.Count || string.IsNullOrWhiteSpace(e.ExpectedOwner) || e.Script != null)
                    || e.Type == "surrender_cost_modifier" && (string.IsNullOrWhiteSpace(e.OtherFaction) || e.Script != null || e.Value < -100 || e.Value > 1000)
                    || e.Type != "faction_create" && (e.InitialResources != null || e.Capital != null)
                    || e.InitialResources is { } initialResources && (initialResources.Money < 0 || initialResources.Industry < 0 || initialResources.Food < 0)
                    || e.Type is not ("faction_create" or "faction_identity") && (e.Name != null || e.Flag != null || e.FlagImage != null || e.Color != null)
                    || e.Name != null && (string.IsNullOrWhiteSpace(e.Name) || e.Name.Length > 128 || e.Name.Any(char.IsControl))
                    || e.Type != "faction_create" && (e.TemplateFaction != null || e.Country != null || e.UnitVariant != null || e.Recruitment != null)
                    || e.Country != null && !ScenarioFactions.CountryId(e.Country)
                    || e.UnitVariant != null && !ScenarioFactions.Code(e.UnitVariant)
                    || e.Recruitment != null && e.Recruitment.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value == null || string.IsNullOrWhiteSpace(p.Value.Veterancy))
                    || e.Type == "relation" && (string.IsNullOrWhiteSpace(e.OtherFaction) || e.Relation is not ("allied" or "neutral" or "hostile" or "default"))
                    || e.Type == "camp" && string.IsNullOrWhiteSpace(e.Camp)
                    || e.Type == "cells_owner" && e.Cells.Count == 0 && string.IsNullOrWhiteSpace(e.Unit)
                    || e.Type is "environment" or "environment_spread" && e.Cells.Count == 0
                    || e.Type is "unit_owner" or "heal" or "destroy_unit" && string.IsNullOrWhiteSpace(e.Unit)
                    || e.Type is "state" or "add_state" && (string.IsNullOrWhiteSpace(e.Key) || !e.Key.StartsWith("scenario/", StringComparison.Ordinal) || e.Key.Length > 512)
                    || e.Type == "morale" && e.Script == null && (e.Value < -3 || e.Value > 1)
                    || e.Type is "environment" or "heal" && e.Script == null && e.Value < 0)
                    throw new RuleViolation("scenario.effect", "Invalid effect in " + ev.Id);
                ScenarioFactions.ValidateAppearance(new(e.Flag, e.FlagImage, e.Color));
                ScenarioArmies.ValidateEffect(e);
                e.Income?.Validate();
                if (e.VictoryRules != null) ExtensionVictory.Validate(e.VictoryRules);
                Handler(e.Script, e.Function, false);
                PreparedScenarioContent.Validated(e);
            }
            if (definition != null)
            {
                PrepareDefinition(definition, ev);
                Volatile.Write(ref definition.Validated, 1);
            }
        }
    }
    private static void Handler(string? script, string? function, bool required)
    {
        if (required && script == null || (script == null) != (function == null) || script != null && (!script.StartsWith("rewrite/", StringComparison.Ordinal)
            || !script.EndsWith(".lua", StringComparison.Ordinal) || script.Contains('\\') || script.Contains(':') || script.Split('/').Any(p => p == ".." || p == "." || p.Length == 0)
            || string.IsNullOrWhiteSpace(function) || !function!.All(c => c == '_' || char.IsLetterOrDigit(c))))
            throw new RuleViolation("scenario.script", "Invalid scenario script handler");
    }

    public static void Validate(WorldState world, bool initial = false)
    {
        if (world.ScenarioEvents == null || world.TriggeredScenarioEvents == null || world.ScenarioChoices == null || world.ScenarioEventProgress == null
            || world.DestroyedScenarioUnits == null || world.DeadScenarioCommanders == null || world.RetiredScenarioUnits == null || world.SpawnedScenarioUnits == null)
            throw new RuleViolation("scenario.state", "Null scenario state collection");
        using (RuleMetrics.Measure("world.validate.scenarioArmies")) ScenarioArmies.ValidateState(world);
        if (world.ScenarioVictory != null)
        {
            ExtensionVictory.Validate(world.ScenarioVictory);
            ExtensionVictory.ValidateTargets(world.ScenarioVictory, world, false,
                id => world.Factions.Any(f => f.Id == id) || ScenarioFactions.Creations(world.ScenarioEvents).Any(e => e.Faction == id));
        }
        if (world.ScenarioEnding != null && (string.IsNullOrWhiteSpace(world.ScenarioEnding) || world.ScenarioEnding.Length > 128
            || world.ScenarioEnding.Any(char.IsControl) || world.Phase != TurnPhase.Finished || world.Outcome == BattleOutcome.Continue))
            throw new RuleViolation("scenario.ending", "An ending requires a finished battle and a valid branch identifier");
        if (world.DestroyedScenarioUnits.Any(string.IsNullOrWhiteSpace) || world.DestroyedScenarioUnits.Distinct().Count() != world.DestroyedScenarioUnits.Count
            || world.DeadScenarioCommanders.Any(string.IsNullOrWhiteSpace) || world.DeadScenarioCommanders.Distinct().Count() != world.DeadScenarioCommanders.Count)
            throw new RuleViolation("scenario.state", "Invalid death history");
        if (world.ScenarioEvents.Count == 0)
        {
            if (world.TriggeredScenarioEvents.Count != 0 || world.ScenarioChoices.Count != 0 || world.ScenarioEventProgress.Count != 0)
                throw new RuleViolation("scenario.state", "Event history has no definitions");
            return;
        }
        using (RuleMetrics.Measure("world.validate.scenarioDefinitions")) ValidateDefinitions(world.ScenarioEvents);
        var byId = world.ScenarioEvents is ScenarioEventCatalog owned ? owned.ById
            : world.ScenarioEvents.ToDictionary(e => e.Id, StringComparer.Ordinal);
        var factions = world.Factions.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var triggered = world.TriggeredScenarioEvents.ToHashSet(StringComparer.Ordinal);
        var creations = ScenarioFactions.Creations(world.ScenarioEvents).ToArray();
        var createdFactions = creations.Select(e => e.Faction).ToHashSet(StringComparer.Ordinal);
        if (createdFactions.Count != creations.Length
            || creations.Any(e => initial && factions.Contains(e.Faction)
                || e.TemplateFaction != null && (createdFactions.Contains(e.TemplateFaction) || !factions.Contains(Faction(world, e.TemplateFaction)))))
            throw new RuleViolation("scenario.faction_definition", "New factions need unique IDs and an existing initial template");
        foreach (var p in world.ScenarioEventProgress)
        {
            var repeat = byId.GetValueOrDefault(p.Key)?.Repeat;
            if (repeat == null || p.Value == null || !triggered.Contains(p.Key) || p.Value.Occurrences < 1
                || p.Value.LastRound < repeat.StartRound || p.Value.LastRound > world.Round || p.Value.LastRound > repeat.EndRound
                || (p.Value.LastRound - repeat.StartRound) % repeat.EveryRounds != 0 || p.Value.Occurrences > repeat.MaxOccurrences
                || p.Value.Occurrences > (p.Value.LastRound - repeat.StartRound) / repeat.EveryRounds + 1)
                throw new RuleViolation("scenario.state", "Invalid recurring event progress");
        }
        bool KnownFaction(string selector) => selector is "@player" or "@active" || factions.Contains(selector) || createdFactions.Contains(selector);
        if (!factions.Contains(world.ScenarioPlayerFaction!) || triggered.Count != world.TriggeredScenarioEvents.Count
            || triggered.Any(id => id == null || !byId.ContainsKey(id))
            || world.ScenarioChoices.Any(p => !triggered.Contains(p.Key)
                || byId.GetValueOrDefault(p.Key)?.Popup?.Choices.Any(c => c.Id == p.Value) != true))
            throw new RuleViolation("scenario.state", "Invalid scenario event state");
        using var referenceDiagnostic = RuleMetrics.Measure("world.validate.scenarioReferences");
        bool ownedLocations = world.ScenarioEvents is ScenarioEventCatalog catalog && catalog.Locations.Valid(world);
        foreach (var ev in !initial && world.ScenarioEvents is ScenarioEventCatalog references
            ? references.ReferenceDefinitions : world.ScenarioEvents)
        {
            if (ev.Repeat != null && triggered.Contains(ev.Id) && !world.ScenarioEventProgress.ContainsKey(ev.Id))
                throw new RuleViolation("scenario.state", "Recurring event is missing progress");
            foreach (var c in ReferenceConditions(ev, initial))
                if (!KnownFaction(c.Faction) || c.OtherFaction != null && !KnownFaction(c.OtherFaction)
                    || !ownedLocations && c.Cells.Any(i => i < 0 || i >= world.Cells.Count
                        || (WorldUnitLayers.Enabled(world) && c.Type == "unit_at" ? !world.Cells[i].Terrain.Active : !world.Cells[i].Terrain.CanTraverse()))
                    || initial && (c.Unit != null && !ScenarioArmies.KnownUnit(world, c.Unit) || c.Commander != null && !ScenarioArmies.KnownCommander(world, c.Commander)))
                    throw new RuleViolation("scenario.reference", "Unknown condition target in " + ev.Id);
            foreach (var e in ReferenceEffects(ev, initial))
            {
                if (!KnownFaction(e.Faction) || e.OtherFaction != null && (!KnownFaction(e.OtherFaction) || e.Faction == e.OtherFaction
                        || initial && e.Faction != "@active" && e.OtherFaction != "@active" && Faction(world, e.Faction) == Faction(world, e.OtherFaction))
                    || (!ownedLocations || e.Type == "unit_spawn" && e.UnitTemplate != null)
                        && e.Cells.Any(i => !ScenarioArmies.ValidLocation(world, e, i))
                    || e.ExpectedOwner != null && !KnownFaction(e.ExpectedOwner)
                    || initial && e.Unit != null && !ScenarioArmies.KnownUnit(world, e.Unit))
                    throw new RuleViolation("scenario.reference", "Unknown effect target in " + ev.Id);
                if (e.Type is "faction_homeland" or "faction_core" or "core_add" or "core_remove" or "faction_capital"
                    && !ownedLocations && e.Cells.Any(i => !DemandDiplomacy.Counts(world.Cells[i])))
                    throw new RuleViolation("scenario.homeland", "Homeland can only contain eligible buildings in " + ev.Id);
                if (initial && e.Type is "site_income" or "site_income_default" && e.Cells.Any(i => world.Cells[i].BuildingKind == null))
                    throw new RuleViolation("scenario.income_site", "Site income requires existing buildings in " + ev.Id);
                if (!ownedLocations && e.Capital is int capital && (capital < 0 || capital >= world.Cells.Count || !DemandDiplomacy.Counts(world.Cells[capital])))
                    throw new RuleViolation("scenario.capital", "Invalid initial faction capital in " + ev.Id);
                if (e.VictoryRules != null) ExtensionVictory.ValidateTargets(e.VictoryRules, world, initial, id => !id.StartsWith("@", StringComparison.Ordinal) && KnownFaction(id));
            }
            if (ev.Popup != null && triggered.Contains(ev.Id) && !world.ScenarioChoices.ContainsKey(ev.Id)
                && world.PendingDialogue != DialogueId(ev.Id) && !world.QueuedDialogues.Contains(DialogueId(ev.Id)))
                throw new RuleViolation("scenario.state", "Unresolved event popup is missing");
        }
    }

    internal static bool IsFrozenDefinition(ScriptedScenarioEvent e) => frozen.TryGetValue(e, out var definition)
        && definition.MutableEffects.Count == 0 && Volatile.Read(ref definition.Validated) != 0;

    private static bool MutablePayload(ScenarioEffect effect) => !PreparedScenarioContent.Owns(effect)
        && (effect.UnitTemplate != null || effect.CommanderTemplate != null || effect.VictoryRules != null || effect.Recruitment != null);

    private static void ValidateMutablePayload(ScenarioEffect effect, string eventId)
    {
        if (effect.Recruitment != null && effect.Recruitment.Any(p => string.IsNullOrWhiteSpace(p.Key)
            || p.Value == null || string.IsNullOrWhiteSpace(p.Value.Veterancy)))
            throw new RuleViolation("scenario.effect", "Invalid effect in " + eventId);
        ScenarioArmies.ValidateEffect(effect);
        if (effect.VictoryRules != null) ExtensionVictory.Validate(effect.VictoryRules);
    }

    public static ScriptedScenarioEvent Copy(ScriptedScenarioEvent e)
    {
        frozen.TryGetValue(e, out var previous);
        if (previous != null && previous.MutableEffects.Count == 0) return e;
        // Own the immutable event shell even when its nested templates must stay
        // mutable. Copy and revalidate those payloads independently on every use.
        ScenarioCondition Condition(ScenarioCondition c) => c with {
            Cells = Array.AsReadOnly(c.Cells.ToArray()), Conditions = Array.AsReadOnly(c.Conditions.Select(Condition).ToArray()) };
        ScenarioEffect Effect(ScenarioEffect effect) => PreparedScenarioContent.Owns(effect) ? effect : (MutablePayload(effect) ? Copy(effect) : effect)
            with { Cells = Array.AsReadOnly(effect.Cells.ToArray()), ExcludedUnits = Array.AsReadOnly(effect.ExcludedUnits.ToArray()) };
        var copy = e with { Condition = Condition(e.Condition),
            Effects = Array.AsReadOnly(e.Effects.Select(Effect).ToArray()),
            InsufficientResourcesEffects = Array.AsReadOnly(e.InsufficientResourcesEffects.Select(Effect).ToArray()),
            Popup = e.Popup == null ? null : e.Popup with { Choices = Array.AsReadOnly(e.Popup.Choices.Select(c => c with {
                Condition = c.Condition == null ? null : Condition(c.Condition), Effects = Array.AsReadOnly(c.Effects.Select(Effect).ToArray()) }).ToArray()) } };
        var definition = new FrozenDefinition {
            MutableEffects = Array.AsReadOnly(UncachedEffects(copy).Where(MutablePayload).ToArray())
        };
        if (previous != null && Volatile.Read(ref previous.Validated) != 0)
        {
            // Only this constructor inherits the shell proof. Record clones,
            // external wrappers and deserialized definitions have no certificate.
            PrepareDefinition(definition, copy);
            definition.Validated = 1;
        }
        frozen.Add(copy, definition);
        return copy;
    }
    public static ScenarioEffect CopyEffect(ScenarioEffect e) => PreparedScenarioContent.Owns(e) ? e : Copy(e);
    private static ScenarioEffect Copy(ScenarioEffect e) => ScenarioArmies.Copy(e) with { Cells = e.Cells.ToArray(), ExcludedUnits = e.ExcludedUnits.ToArray(),
        VictoryRules = e.VictoryRules == null ? null : ExtensionVictory.Copy(e.VictoryRules),
        Recruitment = e.Recruitment?.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal) };
}
