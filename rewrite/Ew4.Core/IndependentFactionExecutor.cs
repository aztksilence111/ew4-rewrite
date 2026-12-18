using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Ew4.Core;

// Executes certified rear actions against private worlds. A lane owns its
// faction startup and local movement region until its patch is published.
// Combat, global events and unknown callbacks keep the ordinary ordered lane.
internal sealed class IndependentFactionExecutor : IDisposable
{
    private sealed record Patch(string Owner, FactionState Faction, UnitState[] Units,
        Dictionary<string, long?> State,
        WorldNotice[] Notices, WorldMovement[] Movements, int Actions,
        IReadOnlyDictionary<string, double>? Phases, IReadOnlyDictionary<string, long>? Counts);
    private sealed record Pending(string Owner, GroupTaskScheduler.Job<Patch?> Job,
        PlanningVersions.Certificate Certificate);
    private readonly List<Pending> pending = new();
    private readonly HashSet<string> offered = new(StringComparer.Ordinal);
    private GroupTaskScheduler? scheduler;
    private readonly int workers;
    internal IndependentFactionExecutor(int workers = 2) => this.workers = Math.Clamp(workers, 1, 2);
    private bool started;
    private string? plannedFaction;
    private int round;
    private const int Window = 2, LookAhead = 6;

    private static string Block(WorldState world, int cell) => cell % world.Width / 8 + ":" + cell / world.Width / 8;
    private static bool QuietUnit(WorldState world, UnitState unit, WorldAiRules ai, WorldTurnRules turns)
    {
        if (unit.Burning != 0 || unit.Orders.Count != 0 || unit.Maneuvers.Count != 0 || unit.OrderMorale.Count != 0
            || unit.Combatant.Statuses.Count != 0) return false;
        foreach (var bus in new[] { ai.Movement.Extensions, turns.Extensions }.Where(bus => bus != null).Distinct())
            if (bus!.HasScriptedMovementBudget(unit.Combatant) || bus.Bound(unit.Combatant).Any(binding =>
                binding.Skill.Order != null || binding.Skill.Maneuver != null || binding.Skill.TerritoryAura != null
                || binding.Skill.RecoveryNetwork != null || binding.Skill.Kind == "active"
                || binding.Skill.Effects.Any(effect => effect.Event is "turn.start" or "turn.end" or "unit.move_end" or "unit.captured"))) return false;
        return true;
    }
    private static bool GlobalBarrier(WorldState world, WorldAiRules ai, WorldTurnRules turns)
    {
        using var timing = RuleMetrics.Measure("ai.independent.globalBarrier");
        string? reason = world.Phase != TurnPhase.Active || world.PendingDialogue != null || world.PendingOrderAction != null
            || world.Outcome != BattleOutcome.Continue ? "phase"
            : !ScenarioRules.NoDueCandidateEvents(world) ? "dueScenario"
            : ScenarioRules.Pending(world) != null || StoryPlayback.Current(world) != null ? "story"
            : world.Events.Any(ev => !world.TriggeredEvents.Contains(ev.Id)) ? "legacyEvents"
            : turns.Victory.Custom != null || ai.Movement.Victory.Custom != null ? "customVictory"
            : !PlanningScope.CanQueryWorld(world) || !PlanningScope.CanQuery(ai.Movement) ? "unsupportedQueries" : null;
        if (reason != null && RuleMetrics.Enabled) RuleMetrics.Count("ai.independent.blocked." + reason);
        return reason != null;
    }

    // Integer geometry bounds all affordable steps (minimum edge cost is one).
    // Ownership is indexed already; there is no country-pair conflict matrix.
    private static HashSet<string> Footprint(WorldState world, FactionState faction, PlanningQueries queries,
        WorldAiRules ai, WorldTurnRules turns, bool startup = false, UnitState? actor = null)
    {
        using var timing = RuleMetrics.Measure("ai.independent.footprint");
        var blocks = new HashSet<string>(StringComparer.Ordinal);
        var map = new HexMap(world.Width, world.Height);
        foreach (int cell in queries.OwnedCells.GetValueOrDefault(faction.Id) ?? Array.Empty<int>())
        {
            if (startup && world.Cells[cell].BuildingKind == null) continue;
            foreach (int neighbor in map.Within(cell, 1, true)) blocks.Add(Block(world, neighbor));
        }
        foreach (var unit in queries.OwnedUnits.GetValueOrDefault(faction.Id) ?? Array.Empty<UnitState>())
        {
            int budget = Math.Max(Math.Max(unit.RemainingMovement, unit.ExtensionMovementLimit ?? 0),
                Math.Max(unit.Combatant.Profile.Movement, Math.Max(turns.Extensions?.MovementBudget(unit.Combatant) ?? 0,
                    ai.Movement.Extensions?.MovementBudget(unit.Combatant) ?? 0)));
            int radius = startup && unit.Id != actor?.Id ? 2
                : checked(budget + unit.Combatant.MaximumRange + (ai.Movement.Extensions?.PresetRangeCeiling ?? 0) + 3);
            foreach (int cell in map.Within(unit.Cell, Math.Min(radius, world.Width + world.Height), true))
                blocks.Add(Block(world, cell));
        }
        return blocks;
    }
    internal void Applied(WorldState before, WorldState after, WorldWriteJournal.Changes changes)
    {
        started = true;
        // Certificates receive fine-grained invalidation from PlanningVersions.
        // Unknown changes never grant permission to merge an old worker world.
        if (!changes.Known || before.Round != after.Round || !CopiedConfigurationIdentity.Same(before.DiplomaticRelations, after.DiplomaticRelations)
            || before.ActiveFaction != after.ActiveFaction || before.Phase != after.Phase)
            CancelPending();
    }
    private void CancelPending()
    {
        RuleMetrics.Count("ai.independent.cancelled", pending.Count);
        foreach (var lane in pending) scheduler?.Cancel(lane.Job); pending.Clear();
    }

    internal void Pump(WorldState world, WorldAiRules ai, WorldTurnRules turns, GroupAiController groups,
        PlanningVersions versions)
    {
        using var timing = RuleMetrics.Measure("ai.independent.pump");
        if (round != world.Round) { CancelPending(); offered.Clear(); round = world.Round; started = false; plannedFaction = null; }
        if (!started || pending.Count >= Window || plannedFaction == world.ActiveFaction) return;
        plannedFaction = world.ActiveFaction;
        if (GlobalBarrier(world, ai, turns)) return;
        RuleMetrics.Count("ai.independent.windowsObserved");
        var queries = PlanningScope.Queries(world);
        if (queries == null || world.Cells is not FrozenWorldCells) return;
        var map = new HexMap(world.Width, world.Height);
        int active = world.Factions.ToList().FindIndex(faction => faction.Id == world.ActiveFaction);
        var predecessors = Footprint(world, world.Factions[active], queries, ai, turns);
        for (int index = active + 1, inspected = 0; index < world.Factions.Count && inspected++ < LookAhead && pending.Count < Window; index++)
        {
            var faction = world.Factions[index];
            RuleMetrics.Count("ai.independent.countriesInspected");
            if (!GroupAiController.Autonomous(faction)) break;
            if (faction.Defeated) continue;
            // Every skipped predecessor still constrains later candidates.
            // Its full potential action range is distinct from this candidate's
            // startup plus one actual local action domain.
            var precedingArea = Footprint(world, faction, queries, ai, turns);
            bool alreadyOffered = offered.Contains(faction.Id);
            var earlier = new HashSet<string>(predecessors, StringComparer.Ordinal);
            predecessors.UnionWith(precedingArea);
            if (alreadyOffered) { RuleMetrics.Count("ai.independent.alreadyOffered"); continue; }
            var units = queries.OwnedUnits.GetValueOrDefault(faction.Id) ?? Array.Empty<UnitState>();
            var owned = (queries.OwnedCells.GetValueOrDefault(faction.Id) ?? Array.Empty<int>()).ToHashSet();
            if (units.Count == 0 || units.Any(unit => !QuietUnit(world, unit, ai, turns))
                || units.Any(unit => !owned.Contains(unit.Cell)))
            { RuleMetrics.Count("ai.independent.localDomainRejected"); continue; }

            // Shared responsibilities are chosen by the main group's controller;
            // workers materialize and EXECUTE the assigned local action once.
            var view = world with { ActiveFaction = faction.Id };
            var responsibility = groups.FutureTask(view, ai, faction);
            if (responsibility == null) continue;
            var actor = responsibility.Value;
            if (world.Cells[actor.Unit.Cell].Terrain.Sea) continue;
            int radius = checked(actor.Unit.Combatant.Profile.Movement + actor.Unit.Combatant.MaximumRange
                + (ai.Movement.Extensions?.PresetRangeCeiling ?? 0) + 3);
            if (queries.Nearby(map, actor.Unit.Cell, radius, true).Any(other => other.Owner != faction.Id))
            { RuleMetrics.Count("ai.independent.actorDomainRejected"); continue; }
            var area = Footprint(world, faction, queries, ai, turns, startup: true, actor: actor.Unit);
            if (area.Overlaps(earlier)) { RuleMetrics.Count("ai.independent.overlapping"); continue; }
            var goals = groups.Goals(view, actor.Unit, actor.Mission).ToArray();
            if (goals.Length == 0) continue;
            var reads = new List<PlanningReadKey> { new("header", "turn"), new("army", faction.Id), new("army-profile", faction.Id),
                new("assets", faction.Id) };
            foreach (string block in area) { reads.Add(new("region-unit", block)); reads.Add(new("ownership", block)); }
            foreach (int goal in goals) reads.Add(new("ownership", Block(world, goal)));
            reads.Add(new("state", "orders/turn/" + faction.Id));
            foreach (var unit in units)
            { reads.Add(new("unit", unit.Id)); reads.Add(new("state-group", "orders/unit." + unit.Id)); }
            var access = new GroupTaskScheduler.Access();
            access.Writes.Add("faction:" + faction.Id);
            foreach (string block in area) access.Writes.Add("region:" + block);
            foreach (int goal in goals) access.Reads.Add("region:" + Block(world, goal));
            bool diagnostic = RuleMetrics.Enabled;
            string owner = faction.Id, actorId = actor.Unit.Id;
            var snapshot = world;
            bool indexedSettlement = RoundPlanningContext.Current!.IndexedFactionSettlement;
            var sharedQueries = queries.CandidateWorkerFork(actor.Unit, ai);
            var sharedNavigation = RoundPlanningContext.Current!.SharedNavigationReads;
            scheduler ??= new GroupTaskScheduler(workers);
            var job = scheduler.Submit(access, token => Execute(snapshot, owner, actorId, goals, owned, ai, turns,
                sharedQueries, sharedNavigation, indexedSettlement, diagnostic, token));
            pending.Add(new(owner, job, versions.Capture(reads))); offered.Add(owner);
            RuleMetrics.Count("ai.independent.submitted");
        }
    }
    private static Patch? Execute(WorldState source, string owner, string actorId, int[] goals, HashSet<int> owned,
        WorldAiRules ai, WorldTurnRules turns, PlanningQueries sharedQueries, RoundNavigationReadCache sharedNavigation,
        bool indexedSettlement, bool diagnostic, CancellationToken cancellation)
    {
        using var metrics = diagnostic ? RuleMetrics.Begin() : null;
        using var duration = RuleMetrics.Measure("ai.independent.execute");
        Patch NoAction(string reason)
        {
            if (RuleMetrics.Enabled) RuleMetrics.Count("ai.independent.workerRejected." + reason);
            duration?.Dispose();
            return new(owner, source.Factions.Single(faction => faction.Id == owner), [], new(), [], [], 0,
                metrics?.Snapshot(), metrics?.Counts());
        }
        using var round = new RoundPlanningContext(1, cancellation, sharedNavigation, indexedFactionSettlement: indexedSettlement);
        round.CertifyUnitCopies = true;
        round.SeedWorkerQueries(source, sharedQueries);
        round.ValidatedWorlds.Add(source);
        using var scope = PlanningScope.Begin(ai, new WorldProductionRules(), turns, snapshots: true);
        var begun = WorldTurns.StartIndependentFaction(source, owner, turns);
        var world = begun.State;
        if (!ReferenceEquals(world.Cells, source.Cells)) return NoAction("startupTerritory");
        round.SeedWorkerQueries(world, sharedQueries.Successor(world));
        var actor = PlanningScope.Queries(world)!.Units[actorId];
        // The original rules perform movement, action consumption and morale.
        var command = WorldAi.LocalAssignedMove(world, actor, goals, owned, ai);
        if (command == null) return NoAction("noAdvance");
        var plan = new AiUnitPlan(world.Revision, actor.Id, world.AiRandomState, world.AiRandomState,
            new[] { new AiCandidate<WorldAiCommand>(command, 1) });
        var change = WorldAi.ExecuteUnit(world, plan, ai, new WorldBattleRules());
        var next = change.State;
        if (next.RandomState != source.RandomState || next.AiRandomState != source.AiRandomState
            || next.PendingDialogue != null || next.PendingOrderAction != null || next.Phase != TurnPhase.Active
            || !ReferenceEquals(next.Cells, source.Cells))
            return NoAction("actionDomain");
        var beforeUnits = source.Units.ToDictionary(unit => unit.Id, StringComparer.Ordinal);
        var changed = new List<UnitState>();
        foreach (var unit in next.Units)
        {
            if (!beforeUnits.TryGetValue(unit.Id, out var before)) return NoAction("unitCreated");
            if (unit == before || CopiedConfigurationIdentity.Same(unit, before)) continue;
            if (unit.Owner != owner) return NoAction("foreignUnit");
            changed.Add(unit);
        }
        if (next.Units.Count != source.Units.Count) return NoAction("unitRemoved");
        var states = source.ExtensionState.Keys.Concat(next.ExtensionState.Keys).Distinct(StringComparer.Ordinal)
            .Where(key => source.ExtensionState.TryGetValue(key, out long before) != next.ExtensionState.TryGetValue(key, out long after)
                || before != after).ToDictionary(key => key,
                    key => next.ExtensionState.TryGetValue(key, out long value) ? (long?)value : null, StringComparer.Ordinal);
        duration?.Dispose();
        return new(owner, next.Factions.Single(faction => faction.Id == owner), changed.ToArray(), states,
            begun.Notices.Concat(change.Notices).ToArray(), change.Movements.ToArray(), 1,
            metrics?.Snapshot(), metrics?.Counts());
    }
    internal WorldChange? TakeReady(WorldState world, PlanningVersions versions)
    {
        using var timing = RuleMetrics.Measure("ai.independent.takeReady");
        for (int index = 0; index < pending.Count; index++)
        {
            var lane = pending[index];
            if (!versions.Matches(lane.Certificate))
            { scheduler!.Cancel(lane.Job); pending.RemoveAt(index--); RuleMetrics.Count("ai.independent.invalidated"); continue; }
            if (!lane.Job.Result.IsCompleted) continue;
            pending.RemoveAt(index);
            var patch = scheduler!.Take(lane.Job, RoundPlanningContext.CurrentCancellation);
            if (patch == null) { RuleMetrics.Count("ai.independent.noLocalAction"); return null; }
            if (patch.Phases != null && patch.Counts != null) RuleMetrics.Merge(patch.Phases, patch.Counts);
            if (patch.Actions == 0) { RuleMetrics.Count("ai.independent.noLocalAction"); continue; }
            var units = world.Units;
            var beforeUnits = PlanningScope.Queries(world)!.Units;
            foreach (var unit in patch.Units) units = FrozenWorldUnits.Replace(units, unit.Id, unit);
            var states = new Dictionary<string, long>(world.ExtensionState, StringComparer.Ordinal);
            foreach (var pair in patch.State)
                if (pair.Value.HasValue) states[pair.Key] = pair.Value.Value; else states.Remove(pair.Key);
            var next = world with { Units = units, ExtensionState = states, Revision = checked(world.Revision + patch.Actions),
                Factions = world.Factions.Select(faction => faction.Id == patch.Owner ? patch.Faction : faction).ToArray() };
            foreach (var unit in patch.Units)
                RoundPlanningContext.Current!.Writes.Unit(world, next, beforeUnits[unit.Id], unit,
                    UnitWrite.Position | UnitWrite.Action | UnitWrite.Combat);
            foreach (string key in patch.State.Keys) RoundPlanningContext.Current!.Writes.State(next, next, key);
            RuleMetrics.Count("ai.independent.localPatchesCommitted");
            return new(next, patch.Notices) { Movements = patch.Movements };
        }
        return null;
    }
    public void Dispose() { CancelPending(); scheduler?.Dispose(); scheduler = null; }
}
