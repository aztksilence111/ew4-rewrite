using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Ew4.Core;

// Validation/query proofs and immutable snapshot ownership are independent.
// Only synchronous built-in operations reuse proofs. Certified script adapters
// may share owned cells while retaining full validation and callback isolation.
internal sealed class PlanningScope : IDisposable
{
    [ThreadStatic] private static PlanningScope? current;
    private readonly PlanningScope? previous;
    private readonly HashSet<object>? validated;
    private readonly ConditionalWeakTable<WorldState, PlanningQueries>? queries;
    private readonly HashSet<object>? projections;
    private readonly bool snapshots;
    private readonly HashSet<WorldState>? isolatedWorlds;
    private readonly object? queryRulesEpoch;
    private PlanningScope(bool enabled, bool snapshots = false, bool reuseQueries = true, bool inheritSnapshots = true,
        bool readQueries = false, bool ownedCandidate = false, bool isolatedExecution = false, PlanningTaskContext? task = null)
    {
        previous = current;
        validated = enabled && (ownedCandidate || previous == null || previous.validated != null)
            ? ownedCandidate ? new(IdentityComparer.Instance) : previous?.validated ?? new(IdentityComparer.Instance) : null;
        queries = task?.Queries ?? (!reuseQueries || !(enabled || readQueries) || previous != null && previous.queries == null
            ? null : previous?.queries ?? new());
        if (queries != null && RoundPlanningContext.Current is { } roundQueries) queries = roundQueries.Queries;
        projections = validated == null ? null : ownedCandidate ? new(IdentityComparer.Instance) : previous?.projections ?? new(IdentityComparer.Instance);
        this.snapshots = snapshots || inheritSnapshots && previous?.snapshots == true;
        isolatedWorlds = isolatedExecution ? RoundPlanningContext.Current?.ValidatedWorlds ?? new(IdentityComparer.Instance)
            : enabled || readQueries ? previous?.isolatedWorlds : null;
        // Rules remain caller-owned. Retain spatial facts about the private
        // world, but never retain facts derived from mutable rules across slices.
        queryRulesEpoch = RoundPlanningContext.Current?.RulesIdentity
            ?? (task != null ? WorldExecutionContext.RequestIdentity ?? new object() : previous?.queryRulesEpoch);
        RuleMetrics.Count(validated == null ? "planning.scope.fullValidation" : "planning.scope.reuseValidation");
        RuleMetrics.Count(this.snapshots ? "planning.scope.frozenSnapshots" : "planning.scope.arraySnapshots");
        // A disabled subtree may invoke caller code that mutates shared input.
        // Invalidate ancestor proofs before entry, including exceptional exits.
        if (validated == null)
        {
            if (queries == null)
            {
                WorldExecutionContext.InvalidateChanges();
                RoundPlanningContext.Current?.Morale.Clear();
                RoundPlanningContext.Current?.ScenarioConditions.Clear();
            }
            for (var ancestor = previous; ancestor != null; ancestor = ancestor.previous)
            {
                ancestor.validated?.Clear();
                if (queries == null) ancestor.queries?.Clear();
                if (isolatedWorlds == null) ancestor.isolatedWorlds?.Clear();
                ancestor.projections?.Clear();
            }
        }
        current = this;
    }
    private static bool CanTrust(RuleEventBus? extensions) => extensions == null
        || extensions.Scripts == null && extensions.Skills.Count == 0 && extensions.Statuses.Count == 0;
    internal static bool CanTrust(WorldMoveRules rules) => CanTrust(rules.Extensions) && rules.Victory.Scripts == null;
    internal static bool CanSnapshot(RuleEventBus? bus) => bus?.Scripts == null || bus.Scripts.SupportsImmutableWorldCells;
    private static bool CanSnapshot(WorldMoveRules rules) => CanSnapshot(rules.Extensions)
        && (rules.Victory.Scripts == null || rules.Victory.Scripts.SupportsImmutableWorldCells);
    private static bool CanQuery(RuleEventBus? bus) => bus?.Scripts == null || bus.Scripts.SupportsPlanningQueries;
    internal static bool CanQuery(WorldMoveRules rules) => CanQuery(rules.Extensions)
        && (rules.Victory.Scripts == null || rules.Victory.Scripts.SupportsPlanningQueries);
    internal static bool CanQueryWorld(WorldState state) => state.ScenarioEvents is ScenarioEventCatalog { SupportsPlanningQueries: { } supported }
        ? supported && ScenarioArmies.StoryEffects(state).All(e => CanQuery(e.CommanderTemplate?.Extensions))
        : ScenarioArmies.Effects(state).All(e => CanQuery(e.CommanderTemplate?.Extensions));
    internal static bool CanQueryStep(WorldAiRules ai, WorldProductionRules production, WorldTurnRules turns,
        WorldBattleRules? battle = null) => CanQuery(ai.Movement) && CanQuery(production.Commanders?.Extensions)
        && CanQuery(turns.Extensions) && (turns.Victory.Scripts == null || turns.Victory.Scripts.SupportsPlanningQueries)
        && (battle == null || CanQuery(battle.Combat.Extensions)
            && (battle.Victory.Scripts == null || battle.Victory.Scripts.SupportsPlanningQueries));
    internal static bool CanReuseMovementRange(WorldMoveRules rules, Combatant actor) => CanSnapshot(rules)
        && rules.Extensions?.HasScriptedMovementBudget(actor) != true;
    internal static bool CanSnapshotStep(WorldAiRules ai, WorldProductionRules production, WorldTurnRules turns,
        WorldBattleRules? battle = null) => CanSnapshot(ai.Movement) && CanSnapshot(production.Commanders?.Extensions)
            && CanSnapshot(turns.Extensions) && (turns.Victory.Scripts == null || turns.Victory.Scripts.SupportsImmutableWorldCells)
            && (battle == null || CanSnapshot(battle.Combat.Extensions)
                && (battle.Victory.Scripts == null || battle.Victory.Scripts.SupportsImmutableWorldCells));
    internal static PlanningScope Begin(WorldAiRules rules) => new(CanTrust(rules.Movement), inheritSnapshots: CanSnapshot(rules.Movement),
        readQueries: CanQuery(rules.Movement));
    internal static PlanningScope BeginValidation(bool trusted) => new(trusted, reuseQueries: false, inheritSnapshots: trusted);
    internal static PlanningScope BeginSnapshots(bool supported) => new(false, snapshots: supported, inheritSnapshots: false);
    internal static PlanningScope BeginContentStep(RuleEventBus content, WorldAiRules ai, WorldProductionRules production,
        WorldTurnRules turns, WorldBattleRules battle) => new(CanTrust(content) && CanTrustStep(ai, production, turns, battle),
            snapshots: CanSnapshot(content) && CanSnapshotStep(ai, production, turns, battle), inheritSnapshots: false,
            readQueries: CanQuery(content) && CanQueryStep(ai, production, turns, battle));
    internal static PlanningScope Suspend() => new(false, inheritSnapshots: false);
    internal static PlanningScope BeginTask(PlanningTaskContext task) => new(current?.validated != null, snapshots: true,
        inheritSnapshots: false, readQueries: true, task: task);
    internal static object? QueryRulesEpoch => current?.queryRulesEpoch;
    // ClientGame owns its live world and serializes requests. Only adapters that
    // receive detached tables may use this per-request exact-object memo. It is
    // separate from validation trust used to simplify candidate projections.
    internal static PlanningScope BeginIsolatedExecution(WorldState world, RuleEventBus content, WorldAiRules ai,
        WorldProductionRules production, WorldTurnRules turns, WorldBattleRules battle)
    {
        bool supported = CanQuery(content) && CanQueryStep(ai, production, turns, battle) && CanQueryWorld(world);
        bool trusted = supported && CanTrust(content) && CanTrustStep(ai, production, turns, battle);
        // Keep the pre-existing pure built-in validation scope available. An
        // isolated Mod memo must not disable that faster original-content path.
        return new(trusted, readQueries: supported, isolatedExecution: supported && !trusted);
    }
    internal static PlanningScope BeginOwnedCandidate(WorldActions.MoveCandidateSnapshot snapshot)
    {
        var scope = new PlanningScope(true, snapshots: true, readQueries: true, ownedCandidate: true);
        scope.validated!.Add(snapshot.State);
        return scope;
    }
    internal static PlanningQueries? Queries(WorldState state)
    {
        var scope = current;
        if (scope?.queries == null)
        { RuleMetrics.Count("planning.queries.unavailable"); return null; }
        if (scope.queries.TryGetValue(state, out var value))
        { RuleMetrics.Count("planning.queries.reuse"); return value.Supported ? value : null; }
        RuleMetrics.Count("planning.queries.create");
        value = scope.queries.GetValue(state, value => new(value));
        return value.Supported ? value : null;
    }
    internal static bool IsMovementProjection(WorldState state) => current?.projections?.Contains(state) == true;
    internal static PlanningQueries? ExistingQueries(WorldState state) => current?.queries?.TryGetValue(state, out var queries) == true
        && queries.Supported && (queries.Ready || IsOwnedValidated(state)) ? queries : null;
    internal static void ReadyForPlanning(WorldState state)
    {
        var query = Queries(state);
        if (query == null) WorldActions.Ready(state, state.Revision);
        else query.ValidateReadSource();
    }
    internal static bool FrozenSnapshots => current?.snapshots == true;
    internal static bool IsValidated(object value) => current?.validated?.Contains(value) == true;
    internal static bool IsOwnedValidated(WorldState world) => IsValidated(world)
        || RoundPlanningContext.Current != null && current?.isolatedWorlds?.Contains(world) == true;
    // This only retains detached input containers. It never grants a validity
    // proof to the action's output, which still runs its normal validator.
    internal static bool CanRetainOwnedState(WorldState world, RuleEventBus? bus) =>
        RoundPlanningContext.Current != null && FrozenSnapshots && IsOwnedValidated(world)
        && world.Cells is FrozenWorldCells && world.Units is FrozenWorldUnits or DetachedUnitSnapshot
        && CanQuery(bus) && CanSnapshot(bus) && CanQueryWorld(world);
    private static void ProveDerived(WorldState before, WorldState next)
    {
        if (current?.validated?.Contains(before) == true) current.validated.Add(next);
        if (current?.isolatedWorlds?.Contains(before) == true) current.isolatedWorlds.Add(next);
        if (current?.projections?.Contains(before) == true) current.projections.Add(next);
    }
    private static bool OwnsUnit(WorldState state, UnitState unit) => Queries(state) is { } queries
        ? ReferenceEquals(queries.Units.GetValueOrDefault(unit.Id), unit) : state.Units.Any(value => ReferenceEquals(value, unit));
    internal static WorldState WithExtensionValue(WorldState state, string key, long value)
    {
        if (state.ExtensionState.TryGetValue(key, out long previous) && previous == value) return state;
        IReadOnlyDictionary<string, long> counters;
        // The counter container owns/copies its input independently of whether
        // unrelated world fields have passed validation. Keep those proofs
        // separate: an unvalidated world may use pages, never gain a proof.
        if (RoundPlanningContext.Current != null && FrozenSnapshots)
        {
            counters = FrozenExtensionState.Update(state.ExtensionState, new[] { (key, value) });
            if (!IsOwnedValidated(state)) RuleMetrics.Count("extension.state.unvalidatedSnapshotWrites");
        }
        else
        {
            var copy = state.ExtensionState.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            copy[key] = value; counters = copy;
        }
        var next = state with { ExtensionState = counters };
        RoundPlanningContext.Current?.Writes.State(state, next, key);
        if (RoundPlanningContext.Current != null && IsOwnedValidated(state) && !string.IsNullOrWhiteSpace(key)
            && key.Length <= 512 && counters.Count <= 100_000)
        {
            // World invariants constrain only counter keys/count. Scenario
            // conditions remain live and read the new values normally.
            ProveDerived(state, next); RuleMetrics.Count("ai.roundJob.extensionValueProofs");
            RoundPlanningContext.PreserveHostilePositions(state, next);
            if (VerifyMovementProjections) next.ValidateUncached();
        }
        return next;
    }
    internal static WorldState WithExtensionValues(WorldState state, params (string Key, long Value)[] values)
    {
        if (RoundPlanningContext.Current != null && FrozenSnapshots)
        {
            var frozen = FrozenExtensionState.Update(state.ExtensionState, values);
            if (ReferenceEquals(frozen, state.ExtensionState)) return state;
            var updated = state with { ExtensionState = frozen };
            foreach (var (key, _) in values) RoundPlanningContext.Current.Writes.State(state, updated, key);
            if (IsOwnedValidated(state) && frozen.Count <= 100_000 && values.All(p => !string.IsNullOrWhiteSpace(p.Key) && p.Key.Length <= 512))
            {
                ProveDerived(state, updated);
                RoundPlanningContext.PreserveHostilePositions(state, updated);
                if (VerifyMovementProjections) updated.ValidateUncached();
            }
            if (!IsOwnedValidated(state)) RuleMetrics.Count("extension.state.unvalidatedSnapshotWrites");
            RuleMetrics.Count("execution.extension.batchWrites", values.Length);
            return updated;
        }
        Dictionary<string, long>? counters = null;
        foreach (var (key, value) in values)
        {
            var source = counters ?? state.ExtensionState;
            if (source.TryGetValue(key, out long previous) && previous == value) continue;
            counters ??= state.ExtensionState.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            counters[key] = value;
        }
        if (counters == null) return state;
        var next = state with { ExtensionState = counters };
        foreach (var (key, _) in values) RoundPlanningContext.Current?.Writes.State(state, next, key);
        if (RoundPlanningContext.Current != null && IsOwnedValidated(state) && counters.Count <= 100_000
            && values.All(p => !string.IsNullOrWhiteSpace(p.Key) && p.Key.Length <= 512))
        {
            ProveDerived(state, next);
            RoundPlanningContext.PreserveHostilePositions(state, next);
            if (VerifyMovementProjections) next.ValidateUncached();
        }
        RuleMetrics.Count("execution.extension.batchWrites", values.Length);
        return next;
    }
    internal static WorldState WithActionUsage(WorldState state, UnitState unit, bool acted, int movement)
    {
        bool owned = OwnsUnit(state, unit);
        var updated = unit with { Acted = acted, RemainingMovement = movement };
        var next = state with { Revision = checked(state.Revision + 1),
            Units = FrozenWorldUnits.Replace(state.Units, unit.Id, updated) };
        if (owned) RoundPlanningContext.Current?.Writes.Unit(state, next, unit, updated, UnitWrite.Action);
        if (RoundPlanningContext.Current != null && IsOwnedValidated(state) && movement >= 0
            && movement <= (unit.ExtensionMovementLimit ?? unit.Combatant.Profile.Movement)
            && owned)
        {
            ProveDerived(state, next); RuleMetrics.Count("ai.roundJob.actionUsageProofs");
            RoundPlanningContext.PreserveHostilePositions(state, next);
            if (VerifyMovementProjections) next.ValidateUncached();
        }
        return next;
    }
    internal static WorldState WithLocalMorale(WorldState state, IReadOnlyList<UnitState> units)
    {
        var next = state with { Units = units };
        if (RoundPlanningContext.Current == null || !IsOwnedValidated(state) || units.Count != state.Units.Count) return next;
        var writes = new List<WorldWriteJournal.UnitDelta>();
        for (int index = 0; index < units.Count; index++)
        {
            var old = state.Units[index]; var unit = units[index];
            if (ReferenceEquals(old, unit)) continue;
            if (unit with { LocalPenalty = old.LocalPenalty, Morale = old.Morale, Combatant = old.Combatant } != old
                || unit.Morale with { Effective = old.Morale.Effective } != old.Morale
                || unit.Combatant with { Morale = old.Combatant.Morale } != old.Combatant) return next;
            unit.Morale.Validate(); unit.Combatant.Validate();
            if (unit.LocalPenalty is < 0 or > 2 || unit.Morale.Effective != unit.Combatant.Morale) return next;
            RuleMetrics.Count("ai.roundJob.moraleCheckedUnits");
            writes.Add(new(old, unit, UnitWrite.Combat));
        }
        if (writes.Count == 0) RoundPlanningContext.Current.Writes.Alias(state, next);
        else foreach (var write in writes) RoundPlanningContext.Current.Writes.Unit(state, next, write.Before, write.After, write.Fields);
        ProveDerived(state, next); RuleMetrics.Count("ai.roundJob.moraleProofs");
        RoundPlanningContext.PreserveHostilePositions(state, next);
        if (VerifyMovementProjections) next.ValidateUncached();
        return next;
    }
    internal static WorldState WithLocalMoraleChanges(WorldState state, IReadOnlyList<(UnitState Before, UnitState After)> changed)
    {
        var updates = new UnitState[changed.Count];
        for (int index = 0; index < changed.Count; index++)
        {
            var (old, unit) = changed[index];
            // This writer owns the only mutable fields; retain every other
            // field from the source instead of trusting a caller's record.
            var updated = old with { LocalPenalty = unit.LocalPenalty, Morale = old.Morale with { Effective = unit.Morale.Effective },
                Combatant = old.Combatant with { Morale = unit.Combatant.Morale } };
            updated.Morale.Validate(); updated.Combatant.Validate();
            if (updated.LocalPenalty is < 0 or > 2 || updated.Morale.Effective != updated.Combatant.Morale)
                throw new RuleViolation("world.unit", "Invalid local morale state");
            updates[index] = updated;
            RuleMetrics.Count("ai.roundJob.moraleCheckedUnits");
        }
        var next = state with { Units = FrozenWorldUnits.ReplaceMany(state.Units, updates) };
        for (int index = 0; index < updates.Length; index++)
            RoundPlanningContext.Current?.Writes.Unit(state, next, changed[index].Before, updates[index], UnitWrite.Combat);
        RuleMetrics.Count("execution.morale.batchCommits");
        if (RoundPlanningContext.Current != null && IsOwnedValidated(state))
        {
            ProveDerived(state, next); RoundPlanningContext.PreserveHostilePositions(state, next);
            RuleMetrics.Count("ai.roundJob.moraleProofs");
            if (VerifyMovementProjections) next.ValidateUncached();
        }
        return next;
    }
    internal static T PreserveCopy<T>(T source, T copy) where T : class
    {
        if (IsValidated(source)) current!.validated!.Add(copy);
        // Copy detached every mutable container without changing its values.
        // Keep the isolated proof within this request, including for Mod worlds
        // that deliberately cannot use the pure built-in validation scope.
        if (source is WorldState world && copy is WorldState next
            && current?.isolatedWorlds?.Contains(world) == true)
            current.isolatedWorlds.Add(next);
        if (source is WorldState projection && copy is WorldState projected && IsMovementProjection(projection))
            current?.projections?.Add(projected);
        if (source is WorldState original && copy is WorldState copied)
        {
            if (RoundPlanningContext.Current != null)
            {
                CopiedConfigurationIdentity.Alias(original.DiplomaticRelations, copied.DiplomaticRelations);
                CopiedConfigurationIdentity.Alias(original.UnitLayers, copied.UnitLayers);
            }
            RoundPlanningContext.Current?.Writes.Alias(original, copied);
            RoundPlanningContext.PreserveHostilePositions(original, copied);
            if (RoundPlanningContext.Current is { } round && round.Queries.TryGetValue(original, out var sourceQueries)
                && round.Queries.TryGetValue(copied, out var targetQueries)) targetQueries.ShareDiplomacyFrom(sourceQueries);
        }
        return copy;
    }
    internal static PlanningScope Begin(WorldAiRules ai, WorldProductionRules production, WorldTurnRules turns,
        WorldBattleRules? battle = null, bool snapshots = false) => new(CanTrustStep(ai, production, turns, battle),
            snapshots && CanSnapshotStep(ai, production, turns, battle), inheritSnapshots: CanSnapshotStep(ai, production, turns, battle),
            readQueries: CanQueryStep(ai, production, turns, battle));
    internal static bool CanTrustStep(WorldAiRules ai, WorldProductionRules production, WorldTurnRules turns,
        WorldBattleRules? battle = null) => CanTrust(ai.Movement) && CanTrust(production.Commanders?.Extensions)
            && CanTrust(turns.Extensions) && turns.Victory.Scripts == null
            && (battle == null || CanTrust(battle.Combat.Extensions) && battle.Victory.Scripts == null);

    internal static WorldState WithAiRandomState(WorldState state, ulong randomState)
    {
        if (state.AiRandomState == randomState) return state;
        var next = state with { AiRandomState = randomState };
        RoundPlanningContext.Current?.Writes.Alias(state, next);
        // No validated constraint depends on this unrestricted ulong. All other
        // fields are inherited here, rather than supplied by a caller.
        if (current?.validated?.Contains(state) == true)
        {
            current.validated.Add(next);
            // Spatial and scoring queries contain no RNG or command state.
        }
        if (current?.isolatedWorlds?.Contains(state) == true) current.isolatedWorlds.Add(next);
        if (current?.queries?.TryGetValue(state, out var queries) == true) current.queries.Add(next, queries);
        return next;
    }
    internal static WorldState WithRevision(WorldState state, long revision)
    {
        if (revision == state.Revision) return state;
        var next = state with { Revision = revision };
        RoundPlanningContext.Current?.Writes.Alias(state, next);
        if (revision >= 0 && current?.validated?.Contains(state) == true) current.validated.Add(next);
        if (revision >= 0 && current?.isolatedWorlds?.Contains(state) == true) current.isolatedWorlds.Add(next);
        if (revision >= 0 && IsMovementProjection(state)) current!.projections!.Add(next);
        return next;
    }

    // Only this constructor can grant the movement proof. No arbitrary next-world
    // or caller-provided mutation list can bypass the full validator.
    internal static WorldState ProjectMovement(WorldState state, UnitState unit, int destination, int remaining,
        IReadOnlyList<CellState> cells, MovementOwnership? ownership = null)
    {
        if (destination < 0 || destination >= cells.Count)
            throw new RuleViolation("world.unit", "Invalid unit state, commander assignment or owner");
        var moved = unit with { Cell = destination, MovedThisTurn = true, RemainingMovement = remaining,
            Combatant = unit.Combatant with { AtSea = !WorldUnitLayers.Air(state, unit) && cells[destination].Terrain.Sea,
                BuildingKind = WorldUnitLayers.GroundAt(state, unit.Combatant.Profile, destination) ? cells[destination].BuildingKind : null } };
        var next = state with { Cells = cells, Units = FrozenWorldUnits.Replace(state.Units, unit.Id, moved),
            Revision = checked(state.Revision + 1) };
        bool owned = OwnsUnit(state, unit);
        if (owned) RoundPlanningContext.Current?.Writes.Movement(state, next, unit, moved, ownership);
        if (WorldUnitLayers.Enabled(state) && RoundPlanningContext.Current == null
            || !IsOwnedValidated(state) || !owned
            || cells.Count != state.Cells.Count)
        {
            RuleMetrics.Count(WorldUnitLayers.Enabled(state) ? "planning.projection.fallback.layers"
                : current == null ? "planning.projection.fallback.scope" : "planning.projection.fallback.state");
            next.Validate(); return next;
        }

        bool controlled = ownership != null && ReferenceEquals(ownership.Source, state) && ReferenceEquals(ownership.Cells, cells);
        foreach (int i in controlled ? ownership!.Changed : Enumerable.Range(0, cells.Count))
        {
            var old = state.Cells[i]; var cell = cells[i];
            if (ReferenceEquals(cell, old)) continue;
            // Capture code may change only ownership. Any future new write falls
            // back to all constraints until its dependencies are explicitly covered.
            if (cell == null || !controlled && cell with { Owner = old.Owner } != old)
            { next.Validate(); return next; }
            if (cell.Owner != null && !state.Factions.Any(f => f.Id == cell.Owner))
                throw new RuleViolation("world.cell", "Invalid cell state or owner");
        }
        if (destination < 0 || destination >= cells.Count || !WorldUnitLayers.ValidTerrain(next, moved.Combatant.Profile, destination)
            || remaining < 0 || remaining > (unit.ExtensionMovementLimit ?? unit.Combatant.Profile.Movement))
            throw new RuleViolation("world.unit", "Invalid unit state, commander assignment or owner");
        var queries = Queries(state);
        var local = queries != null ? queries.Occupants.GetValueOrDefault(destination) ?? Array.Empty<UnitState>()
            : state.Units.Where(u => u.Cell == destination).ToArray();
        var occupants = local.Where(u => !ReferenceEquals(u, unit)).ToArray();
        string camp = queries?.Factions[unit.Owner].Camp ?? state.Factions.Single(f => f.Id == unit.Owner).Camp;
        foreach (string layer in WorldUnitLayers.Occupies(next, moved.Combatant.Profile))
        {
            var sameLayer = occupants.Where(other => WorldUnitLayers.Occupies(next, other.Combatant.Profile).Contains(layer)).ToArray();
            if (sameLayer.Length + 1 > WorldUnitLayers.Capacity(next, layer))
                throw new RuleViolation("world.capacity", "Configured unit capacity exceeded");
            if (sameLayer.Any(other => (queries?.Factions[other.Owner].Camp ?? state.Factions.Single(f => f.Id == other.Owner).Camp) != camp))
                throw new RuleViolation("world.occupants", "Opposing camps cannot share a cell");
        }
        RuleMetrics.Count("ai.roundJob.incrementalMovementProofs");
        if (VerifyMovementProjections) next.ValidateUncached();
        ProveDerived(state, next);
        if (unit.Owner == state.ActiveFaction) RoundPlanningContext.PreserveHostilePositions(state, next);
        if (controlled) current?.projections?.Add(next);
        return next;
    }
    [ThreadStatic] internal static bool VerifyMovementProjections;
    internal static void Validate(object value, Action validate)
    {
        var scope = current;
        if (value is WorldState world && scope?.isolatedWorlds?.Contains(world) == true)
        { RuleMetrics.Count("planning.isolatedWorldValidationReuse"); return; }
        if (scope?.validated?.Contains(value) == true)
        { RuleMetrics.Count("planning.validation.reuse"); return; }
        RuleMetrics.Count("planning.validation.full");
        validate();
        scope?.validated?.Add(value);
        if (value is WorldState completed) scope?.isolatedWorlds?.Add(completed);
    }
    public void Dispose() { current = previous; }
    private sealed class IdentityComparer : IEqualityComparer<object>
    {
        internal static readonly IdentityComparer Instance = new();
        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
        public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
