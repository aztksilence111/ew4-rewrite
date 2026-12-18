using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Linq;
using System.Threading;

namespace Ew4.Core;

// Owned by one round worker. UI polls never enter this context. Exact-object
// validation proofs are bounded to the current action; query indexes survive
// scheduler yields through weak world keys and a stable rules epoch.
internal sealed class RoundPlanningContext : IDisposable
{
    [ThreadStatic] private static RoundPlanningContext? current;
    private readonly RoundPlanningContext? previous;
    internal static RoundPlanningContext? Current => current;
    internal object RulesIdentity { get; } = new();
    internal ConditionalWeakTable<WorldState, PlanningQueries> Queries { get; } = new();
    private sealed class Identity : IEqualityComparer<WorldState>
    {
        internal static readonly Identity Instance = new();
        public bool Equals(WorldState? first, WorldState? second) => ReferenceEquals(first, second);
        public int GetHashCode(WorldState world) => RuntimeHelpers.GetHashCode(world);
    }
    internal HashSet<WorldState> ValidatedWorlds { get; } = new(Identity.Instance);
    internal RoundNavigationScheduler Navigation { get; }
    internal AssignedGoalTerrainCache AssignedGoalTerrain { get; } = new();
    internal List<AiCandidate<WorldAiCommand>> Candidates { get; } = new();
    internal WorldWriteJournal Writes { get; } = new();
    internal bool CertifyUnitCopies { get; set; }
    internal bool IndexedFactionSettlement { get; set; } = true;
    internal PlanningVersions Versions { get; } = new();
    internal GroupAiController Groups { get; }
    internal IndependentFactionExecutor IndependentFactions { get; }
    internal RoundProductionFacts ProductionFacts { get; } = new();
    internal ScenarioConditionMemo ScenarioConditions { get; } = new();
    internal WorldMoraleMemo Morale { get; } = new();
    private readonly ConditionalWeakTable<SiteEndRules, TurnSettlement.PreparedRules> settlementRules = new();
    internal TurnSettlement.PreparedRules SettlementRules(SiteEndRules rules)
    {
        if (settlementRules.TryGetValue(rules, out var prepared) && prepared.Matches(rules))
        { RuleMetrics.Count("turn.settlement.rulesReused"); return prepared; }
        prepared = new TurnSettlement.PreparedRules(rules);
        settlementRules.AddOrUpdate(rules, prepared);
        return prepared;
    }
    private RoundCandidateDag? candidateDag;
    internal RoundCandidateDag CandidateDag => candidateDag ??= new(Versions);
    private RoundCandidatePool? candidatePool;
    internal RoundCandidatePool CandidatePool(int workers) => candidatePool ??= new(workers);
    internal Action<WorldState, WorldAiRules, AiUnitPlan, double>? CandidateTrace { get; set; }
    private readonly CancellationToken cancellation;
    private readonly RoundNavigationReadCache sharedNavigationReads;
    internal RoundNavigationReadCache SharedNavigationReads => sharedNavigationReads;
    internal static void CheckCancellation() => current?.cancellation.ThrowIfCancellationRequested();
    internal static CancellationToken CurrentCancellation => current?.cancellation ?? CancellationToken.None;
    internal static void PreserveHostilePositions(WorldState before, WorldState next)
    {
        if (current == null || !current.Queries.TryGetValue(before, out var source)) return;
        var target = current.Queries.GetValue(next, world => new(world));
        target.ImportIndexes(source.Successor(next));
        target.ShareHostilePositionsFrom(source);
    }
    private readonly ConditionalWeakTable<Combatant, Dictionary<RuleEventBus, (ExtensionSkill Skill, SkillSlot Slot)[]>> bound = new();
    internal (ExtensionSkill Skill, SkillSlot Slot)[] Bound(RuleEventBus bus, Combatant unit)
    {
        var entries = bound.GetOrCreateValue(unit);
        if (entries.TryGetValue(bus, out var cached))
        { RuleMetrics.Count("ai.roundJob.boundSkillReuse"); return cached; }
        var result = sharedNavigationReads.Bindings.Get(bus, unit); entries.Add(bus, result);
        RuleMetrics.Count(result.Length == 0 ? "ai.roundJob.negativeSkillBindings" : "ai.roundJob.skillBindings");
        return result;
    }
    internal RoundPlanningContext(int workers = 2, CancellationToken cancellation = default,
        RoundNavigationReadCache? sharedNavigationReads = null, int groupWorkers = 2, int independentWorkers = 2,
        bool indexedFactionSettlement = true)
    {
        previous = current; current = this; this.cancellation = cancellation;
        IndexedFactionSettlement = indexedFactionSettlement;
        Groups = new(groupWorkers); IndependentFactions = new(independentWorkers);
        this.sharedNavigationReads = sharedNavigationReads ?? new(); Navigation = new(workers, this.sharedNavigationReads.Dependencies);
        RuleMetrics.Count("ai.roundJob.contexts");
    }
    internal void SeedWorkerQueries(WorldState state, PlanningQueries queries)
    { queries.PrepareWorkerEpoch(RulesIdentity); Queries.Add(state, queries); }
    internal void SeedNavigationReads(WorldState world, UnitState unit, WorldAiRules rules)
    {
        var map = new HexMap(world.Width, world.Height);
        // Strategic search can evaluate a regular mover and a hypothetical
        // transport purchase. Publish both immutable movement-query variants.
        var movers = rules.Strategy.Transport == null ? new[] { unit } : new[] { unit, unit with { Transport = true } };
        foreach (var mover in movers)
        {
            var movement = WorldActions.MovementContext(world, mover, rules.Movement);
            var search = WorldUnitLayers.Air(world, mover)
                ? rules.Movement.Search with { AllowFirstStepOverdraw = false, AllowOverdrawnEntry = false }
                : rules.Movement.Search;
            var range = Navigation.Reachable(map, movement.Cells, mover.Cell, movement.Actor, search);
            SharedNavigationReads.Publish(map, movement.Cells, mover.Cell, movement.Actor, search, range);
            RuleMetrics.Count("ai.roundJob.candidateSharedIndexPrime");
        }
    }
    internal void Applied(WorldState before, WorldState next)
    {
        var changes = Writes.Take(before, next);
        Versions.Apply(changes, before, next);
        IndependentFactions.Applied(before, next, changes);
        Groups.Applied(before, next, changes);
        // No action may inherit a validity proof just because it was computed
        // on this worker. Writers must validate/prove the actual next object.
        bool valid = ValidatedWorlds.Contains(next);
        ValidatedWorlds.Clear();
        if (valid) ValidatedWorlds.Add(next);
        if (!ReferenceEquals(before, next) && Queries.TryGetValue(before, out var queries))
        {
            var successor = queries.Successor(next, changes);
            if (Queries.TryGetValue(next, out var present)) present.ImportIndexes(successor);
            else Queries.Add(next, successor);
        }
        RuleMetrics.Count("ai.roundJob.applied");
        Writes.Root(next);
    }
    public void Dispose()
    { IndependentFactions.Dispose(); candidateDag?.Close(); candidatePool?.Dispose(); Navigation.Dispose(); Groups.Dispose(); Queries.Clear(); bound.Clear(); ValidatedWorlds.Clear(); current = previous; }
}

// Concurrent reads after the parent has fully published each entry. Mutable
// search queues remain owned by each worker's RoundNavigationScheduler.
internal sealed class RoundNavigationReadCache
{
    internal bool IndexedTargets { get; set; } = true;
    internal bool CandidateGraph { get; set; }
    internal RoundSkillBindings Bindings { get; } = new();
    internal NavigationDependencies Dependencies { get; } = new();
    private readonly record struct Key(int Width, int Height, int Origin, MovementActor Actor, MovementRules Rules);
    private readonly ConditionalWeakTable<MovementCell[], System.Collections.Concurrent.ConcurrentDictionary<Key,
        IReadOnlyDictionary<int, ReachableCell>>> ranges = new();
    private readonly ConditionalWeakTable<MovementCell[], System.Collections.Concurrent.ConcurrentDictionary<Key, int[]>> components = new();
    internal void Publish(HexMap map, MovementCell[] cells, int origin, MovementActor actor, MovementRules rules,
        IReadOnlyDictionary<int, ReachableCell> value) => ranges.GetOrCreateValue(cells)[new(map.Width, map.Height, origin, actor, rules)] = value;
    internal bool TryRange(HexMap map, MovementCell[] cells, int origin, MovementActor actor, MovementRules rules,
        out IReadOnlyDictionary<int, ReachableCell> value)
    {
        value = null!;
        return ranges.TryGetValue(cells, out var known) && known.TryGetValue(new(map.Width, map.Height, origin, actor, rules), out value!);
    }
    private static MovementActor ComponentActor(MovementActor actor) => actor with { Camp = "self", Remaining = actor.FullBudget };
    internal void PublishComponents(HexMap map, MovementCell[] cells, MovementActor actor, MovementRules rules, int[] value) =>
        components.GetOrCreateValue(cells)[new(map.Width, map.Height, -1, ComponentActor(actor), rules)] = value;
    internal bool TryComponents(HexMap map, MovementCell[] cells, MovementActor actor, MovementRules rules, out int[] value)
    {
        value = null!;
        return components.TryGetValue(cells, out var known)
            && known.TryGetValue(new(map.Width, map.Height, -1, ComponentActor(actor), rules), out value!);
    }
}
