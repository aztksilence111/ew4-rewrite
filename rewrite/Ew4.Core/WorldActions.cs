using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public enum BuildingRequirement { Any, Required, Forbidden }
public sealed record RecruitmentOffer
{
    public string Id { get; init; } = "";
    public Combatant? Template { get; init; }
    public Resources Cost { get; init; } = new(0, 0, 0);
    public BuildingRequirement Building { get; init; } = BuildingRequirement.Required;
    public IReadOnlyCollection<string> BuildingKinds { get; init; } = Array.Empty<string>();
    public IReadOnlyDictionary<string, IReadOnlyCollection<int>>? AllowedBuildingLevels { get; init; }
    public int MinimumBuildingLevel { get; init; }
    public bool AllowSea { get; init; } = true;
    public string TurnGroup { get; init; } = "recruitment";
    public int? PerTurnLimit { get; init; }
    public int ConstructionTurns { get; init; }
    public IReadOnlyList<string> UnlockAny { get; init; } = Array.Empty<string>();
    public UnitSupport Support { get; init; } = new();
    public void Validate()
    {
        Cost.Validate();
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(TurnGroup) || PerTurnLimit < 1
            || MinimumBuildingLevel < 0 || ConstructionTurns < 0 || UnlockAny == null || UnlockAny.Any(string.IsNullOrWhiteSpace) || !Enum.IsDefined(typeof(BuildingRequirement), Building)
            || BuildingKinds.Any(string.IsNullOrWhiteSpace)
            || AllowedBuildingLevels != null && AllowedBuildingLevels.Any(p => string.IsNullOrWhiteSpace(p.Key)
                || p.Value == null || p.Value.Count == 0 || p.Value.Any(l => l < 0)))
            throw new RuleViolation("recruit.configuration", "Invalid recruitment configuration");
    }
}

public enum AttackBlock { None, MissingAttacker, MissingDefender, UnderConstruction, AlreadyActed, Stunned, OutOfRange }
public sealed record WorldMoveRules
{
    public RuleEventBus? Extensions { get; init; }
    public MovementRules Search { get; init; } = new();
    public TerritoryMoveRules Territory { get; init; } = new();
    public bool SpendAllMovement { get; init; } = true;
    public string? PlayerCamp { get; init; }
    public VictoryRules Victory { get; init; } = new();
    public IReadOnlyCollection<string> NeutralCamps { get; init; } = Array.Empty<string>();
}
public static class AttackLegality
{
    public static AttackBlock Check(bool attackerPresent, bool defenderPresent, int construction, bool acted,
        int morale, int distance, int minimumRange, int maximumRange)
    {
        if (!attackerPresent) return AttackBlock.MissingAttacker;
        if (!defenderPresent) return AttackBlock.MissingDefender;
        if (construction > 0) return AttackBlock.UnderConstruction;
        if (acted) return AttackBlock.AlreadyActed;
        if (morale == -3) return AttackBlock.Stunned;
        return distance < minimumRange || distance > maximumRange ? AttackBlock.OutOfRange : AttackBlock.None;
    }
}

public static class WorldActions
{
    internal static FactionState Ready(WorldState state, long expectedRevision)
    {
        state.Validate();
        if (expectedRevision != state.Revision) throw new RuleViolation("action.stale", "Command was planned against another state revision");
        if (state.Phase != TurnPhase.Active) throw new RuleViolation("action.phase", "Faction turn is not active");
        if (state.PendingDialogue != null) throw new RuleViolation("action.dialogue_pending", "A dialogue is waiting");
        if (state.PendingOrderAction != null) throw new RuleViolation("orders.reaction", "A skill reaction is waiting");
        var faction = state.Factions.Single(f => f.Id == state.ActiveFaction);
        if (faction.Defeated) throw new RuleViolation("action.defeated", "Active faction has been defeated");
        return faction;
    }

    public static bool CanRecruit(WorldState state, int cell, RecruitmentOffer offer)
    {
        state.Validate(); offer.Validate();
        var faction = state.Factions.Single(f => f.Id == state.ActiveFaction);
        return CanRecruitValidated(state, faction, cell, offer);
    }

    public static Resources RecruitmentCost(WorldState state,int cell,RecruitmentOffer offer,RuleEventBus? extensions=null)
    {
        var builder=offer.Template?.Profile.Category=="fort" && !WorldUnitLayers.Air(state,offer.Template.Profile)
            ? WorldConstruction.FortBuilder(state,cell,state.ActiveFaction):null;
        var native=builder==null?offer.Cost:CommandOrders.Discount(state,builder,"fort",offer.Cost,offer.Cost,extensions);
        return extensions?.OrdersEnabled==true?CommandOrders.RecruitmentPrice(state,cell,offer,native,extensions):native;
    }

    // Finish this read-only batch before pricing extensions run. Each request
    // validates its input; no proof or result survives to the next request.
    internal static IReadOnlyList<RecruitmentOffer> AvailableRecruitment(WorldState state, int cell,
        IReadOnlyCollection<RecruitmentOffer> offers)
    {
        state.Validate();
        var faction = state.Factions.Single(f => f.Id == state.ActiveFaction);
        var result = new List<RecruitmentOffer>();
        int occupants = state.Units.Count(u => u.Cell == cell);
        foreach (var offer in offers)
        {
            offer.Validate();
            if (CanRecruitValidated(state, faction, cell, offer, occupants)) result.Add(offer);
        }
        return result;
    }

    internal static bool CanRecruitValidated(WorldState state, FactionState faction, int cell, RecruitmentOffer offer,
        int? occupants = null, RecruitmentConstructionIndex? constructionIndex = null)
    {
        if (cell < 0 || cell >= state.Cells.Count || state.PendingDialogue != null || state.Phase != TurnPhase.Active
            || offer.UnlockAny.Count > 0 && !offer.UnlockAny.Any(state.TriggeredScenarioEvents.Contains)) return false;
        var site = state.Cells[cell];
        if (site.BuildingConstructionTurns > 0 || CommandOrders.RecruitmentBlocked(state,cell)) return false;
        if (state.Construction?.Enabled == true && site.BuildingKind != null
            && state.Construction.Buildings.TryGetValue(site.BuildingKind, out var production)
            && production.RecruitmentPerTurn > 0 && site.BuildingRecruitsThisTurn >= production.RecruitmentPerTurn) return false;
        if (state.Construction?.Enabled == true && offer.Template != null)
        {
            if (constructionIndex?.TryAllowed(state.Construction, offer.Template.Profile.Id, offer.Id, site, out bool allowed) == true)
            {
                if (!allowed) return false;
            }
            else
            {
                var configured = state.Construction.Buildings.SelectMany(b => b.Value.Recruitment.Select(r => (Kind: b.Key, Offer: r)))
                    .Concat((state.Construction.Recruitment ?? Array.Empty<ModBuildingRecruit>()).SelectMany(r => r.BuildingKinds!.Select(kind => (Kind: kind, Offer: r))))
                    .Where(p => p.Offer.Profile == offer.Template.Profile.Id).ToArray();
                if (configured.Length > 0 && !configured.Any(p => p.Kind == site.BuildingKind && p.Offer.Id == offer.Id
                    && site.BuildingLevel >= p.Offer.MinimumLevel)) return false;
            }
        }
        if (faction.Defeated || (offer.Template == null ? !site.Terrain.CanTraverse() : !WorldUnitLayers.ValidTerrain(state, offer.Template.Profile, cell))
            || site.Owner != faction.Id || (!offer.AllowSea && site.Terrain.Sea)
            || offer.Template?.Profile.Category == "fort" && !WorldUnitLayers.Air(state, offer.Template.Profile) && !JurisdictionClaims.CanBuildFort(state, cell, faction.Id)
            || !faction.Recruitment.ContainsKey(offer.Id)
            || state.Construction?.Enabled == true && offer.Template?.Profile.Category == "fort" && !WorldUnitLayers.Air(state, offer.Template.Profile)
                && WorldConstruction.FortBuilder(state, cell, faction.Id) == null
            || (offer.Building == BuildingRequirement.Required && site.BuildingKind == null)
            || (offer.Building == BuildingRequirement.Forbidden && site.BuildingKind != null)
            || site.BuildingLevel < offer.MinimumBuildingLevel
            || (offer.BuildingKinds.Count > 0 && (site.BuildingKind == null || !offer.BuildingKinds.Contains(site.BuildingKind)))
            || (offer.AllowedBuildingLevels != null && (site.BuildingKind == null
                || !offer.AllowedBuildingLevels.TryGetValue(site.BuildingKind, out var levels) || !levels.Contains(site.BuildingLevel)))
            || (faction.TurnUses.TryGetValue(offer.TurnGroup, out int used) && used >= offer.PerTurnLimit)) return false;
        if ((WorldUnitLayers.Enabled(state) && offer.Template != null
                ? !WorldUnitLayers.HasSpace(state, offer.Template.Profile, faction.Id, cell)
                : (occupants ?? state.Units.Count(u => u.Cell == cell)) >= state.Limits.UnitsPerCell)
            || state.Limits.UnitsPerFaction.HasValue && state.Units.Count(u => u.Owner == faction.Id) >= state.Limits.UnitsPerFaction.Value) return false;
        return true;
    }

    public static WorldChange Recruit(WorldState state, long expectedRevision, int cell, string unitId, RecruitmentOffer offer, RuleEventBus? extensions = null)
    {
        using var actionTiming = RuleMetrics.Measure("action.recruit");
        var faction = Ready(state, expectedRevision);
        if (string.IsNullOrWhiteSpace(unitId) || state.Units.Any(u => u.Id == unitId))
            throw new RuleViolation("recruit.identity", "Recruitment requires a new unit ID");
        if (!CanRecruit(state, cell, offer)) throw new RuleViolation("recruit.site", "Recruitment is not permitted at this site");
        offer=offer with { Cost=RecruitmentCost(state,cell,offer,extensions) };
        if (faction.Resources.Money < offer.Cost.Money || faction.Resources.Industry < offer.Cost.Industry || faction.Resources.Food < offer.Cost.Food)
            throw new RuleViolation("recruit.resources", "Insufficient recruitment resources");
        if (offer.Template == null) throw new RuleViolation("recruit.profile", "Recruitment unit definition is missing");
        offer.Template.Validate();
        var grant = faction.Recruitment[offer.Id];
        var unit = new UnitState
        {
            Id = unitId, Owner = faction.Id, Cell = cell, Veterancy = grant.Veterancy, Transport = grant.Transport,
            Combatant = offer.Template with { Health = offer.Template.MaximumHealth, Morale = 0, ConstructionTurns = offer.ConstructionTurns,
                AtSea = !WorldUnitLayers.Air(state, offer.Template.Profile) && state.Cells[cell].Terrain.Sea,
                BuildingKind = WorldUnitLayers.GroundAt(state, offer.Template.Profile, cell) ? state.Cells[cell].BuildingKind : null },
            RemainingMovement = 0, Acted = true, Support = offer.Support
        };
        var uses = faction.TurnUses.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (extensions != null) unit = unit with { Combatant = extensions.RefreshAttributes(unit.Combatant) };
        uses[offer.TurnGroup] = checked((uses.TryGetValue(offer.TurnGroup, out int previous) ? previous : 0) + 1);
        var updated = faction with
        {
            Resources = new(faction.Resources.Money - offer.Cost.Money, faction.Resources.Industry - offer.Cost.Industry, faction.Resources.Food - offer.Cost.Food),
            TurnUses = uses
        };
        string? builderId = state.Construction?.Enabled == true && offer.Template.Profile.Category == "fort" && !WorldUnitLayers.Air(state, offer.Template.Profile)
            ? WorldConstruction.FortBuilder(state, cell, faction.Id)?.Id : null;
        var recruitCells = state.Cells;
        if (state.Construction?.Enabled == true && state.Cells[cell].BuildingKind is { } kind && state.Construction.Buildings.ContainsKey(kind))
            recruitCells = FrozenWorldCells.SetSiteValue(state.Cells, cell, state.Cells[cell] with {
                BuildingRecruitsThisTurn = checked(state.Cells[cell].BuildingRecruitsThisTurn + 1) });
        var recruitUnits = builderId == null ? state.Units : FrozenWorldUnits.Replace(state.Units, builderId,
            state.Units.Single(u => u.Id == builderId) with { Acted = true, RemainingMovement = 0 });
        var next = state with
        {
            Factions = state.Factions.Select(f => f.Id == faction.Id ? updated : f).ToArray(),
            Cells = recruitCells,
            Units = FrozenWorldUnits.Append(recruitUnits, unit), Revision = checked(state.Revision + 1)
        };
        if (RoundPlanningContext.Current is { } round)
        {
            round.Writes.AddUnit(state, next, FrozenWorldUnits.Find(next.Units, unitId)!);
            round.Writes.Faction(state, next, faction.Id);
            if (!ReferenceEquals(recruitCells, state.Cells)) round.Writes.Sites(state, next, cell);
            if (builderId != null)
                round.Writes.Unit(state, next, FrozenWorldUnits.Find(state.Units, builderId)!,
                    FrozenWorldUnits.Find(next.Units, builderId)!, UnitWrite.Action);
        }
        if (PlanningScope.CanRetainOwnedState(state, extensions)) RuleMetrics.Count("action.recruit.ownedCopyAvoided");
        else using (RuleMetrics.Measure("action.recruit.copy")) next = next.Copy();
        if(extensions?.OrdersEnabled==true)next=CommandOrders.AfterRecruitment(next,cell,offer);
        next = WorldDeaths.RefreshMoraleNear(next, cell);
        next.Validate();
        return new(next, new[] { new WorldNotice("unit.recruited", unitId) });
    }

    public static WorldChange Move(WorldState state, long expectedRevision, string unitId, int destination, WorldMoveRules? configuration = null)
        => MoveCore(state, expectedRevision, unitId, destination, configuration);

    internal static WorldChange MoveWithRange(WorldState state, long expectedRevision, string unitId, int destination,
        WorldMoveRules rules, IReadOnlyDictionary<int, ReachableCell>? range)
        => MoveCore(state, expectedRevision, unitId, destination, rules, range);

    internal static WorldState OrderMove(WorldState state, UnitState unit, int destination,
        IReadOnlyDictionary<int, ReachableCell> range, WorldMoveRules rules)
    {
        var prepared = state with { Units = state.Units.Select(u => u.Id != unit.Id ? u : u with {
            RemainingMovement = Math.Max(1, unit.RemainingMovement), ExtensionMovementLimit = Math.Max(1, unit.ExtensionMovementLimit ?? unit.Combatant.Profile.Movement) }).ToArray() };
        var result = MoveCore(prepared, state.Revision, unit.Id, destination, rules, range).State;
        result=CommandOrders.RestoreOrdinaryMovement(state,result,unit);
        return result with { Revision = state.Revision, Units = result.Units.Select(u => u.Id != unit.Id ? u : u with {
            Acted = unit.Acted, RemainingMovement = unit.RemainingMovement, ExtensionMovementLimit = unit.ExtensionMovementLimit,
            MovedThisTurn = unit.MovedThisTurn, AttackedThisTurn = unit.AttackedThisTurn }).ToArray() };
    }

    internal static WorldChange ProjectMove(WorldState state, string unitId, int destination, WorldMoveRules rules,
        IReadOnlyDictionary<int, ReachableCell> range)
    {
        using var journal = WorldWriteJournal.SuppressProjection();
        using var attribution = RuleMetrics.Attribute("candidate");
        if (PlanningScope.CanTrust(rules))
            return MoveCore(state, state.Revision, unitId, destination, rules, range, true);
        var actor = state.Units.Single(u => u.Id == unitId);
        if (PlanningScope.CanReuseMovementRange(rules, actor.Combatant))
        {
            RuleMetrics.Count("ai.candidateRange.reuse");
            // Reuse only the read-only query. Keep the ordinary copy, validation,
            // callbacks, events and victory evaluation for every candidate.
            return MoveCore(state, state.Revision, unitId, destination, rules, range);
        }
        RuleMetrics.Count("ai.candidateRange.full");
        return Move(state, state.Revision, unitId, destination, rules);
    }

    // This private base has already detached every mutable input from the caller.
    // Built-in writers return new values; detached-table scripts cannot mutate its
    // CLR collections. Siblings may share unchanged data without copying it again.
    internal sealed class MoveCandidateSnapshot
    {
        internal WorldState State { get; }
        private readonly Dictionary<string, MovePreparation> preparations = new(StringComparer.Ordinal);
        private readonly bool reuseCommon;
        internal MoveCandidateSnapshot(WorldState source, WorldMoveRules rules, bool reuseCommon = true)
        {
            this.reuseCommon = reuseCommon;
            if (!PlanningScope.FrozenSnapshots || !PlanningScope.CanQuery(rules) || !PlanningScope.CanQueryWorld(source))
                throw new InvalidOperationException("Candidate snapshot requires detached script inputs");
            // The serialized round already owns this frozen, validated input.
            // Supported adapters receive detached tables; sibling candidates
            // still write private pages and execute all movement reactions.
            bool owned = RoundPlanningContext.Current != null && PlanningScope.IsOwnedValidated(source)
                && source.Cells is FrozenWorldCells && source.Units is FrozenWorldUnits or DetachedUnitSnapshot;
            State = owned ? source : source.Copy();
            RuleMetrics.Count(owned ? "ai.candidateBaseOwnedReuse" : "ai.candidateBaseDetachedCopies");
            State.Validate();
        }
        internal WorldChange Project(string unit, int cell, WorldMoveRules rules, IReadOnlyDictionary<int, ReachableCell> range)
        {
            using var journal = WorldWriteJournal.SuppressProjection();
            if (!PlanningScope.CanQuery(rules)) return ProjectMove(State, unit, cell, rules, range);
            using var candidateScope = PlanningScope.BeginOwnedCandidate(this);
            RuleMetrics.Count("ai.candidateSnapshotReuse");
            var actor = RoundPlanningContext.Current != null && PlanningScope.Queries(State) is { } queries
                ? queries.Units[unit] : State.Units.Single(u => u.Id == unit);
            MovePreparation? preparation = null;
            if (reuseCommon && !preparations.TryGetValue(unit, out preparation))
                preparations.Add(unit, preparation = new MovePreparation(State, actor));
            else if (reuseCommon) RuleMetrics.Count("ai.candidateCommon.reused");
            bool reuseRange = PlanningScope.CanReuseMovementRange(rules, actor.Combatant);
            RuleMetrics.Count(reuseRange ? "ai.candidateRange.reuse" : "ai.candidateRange.full");
            return MoveCore(State, State.Revision, unit, cell, rules,
                reuseRange ? range : null,
                PlanningScope.CanTrust(rules) || RoundPlanningContext.Current != null, candidateSnapshot: true,
                preparation: preparation);
        }
    }

    // Only fixed reads from one detached base are shared. Every candidate
    // still performs ownership writes, reactions, events and output validation.
    private sealed class MovePreparation
    {
        internal WorldState Source { get; }
        internal string UnitId { get; }
        internal HexMap Map { get; }
        internal bool Air { get; }
        internal int[] OriginNeighbors { get; }
        private readonly PlanningQueries? queries;
        private readonly HashSet<int>? fallback;
        private readonly Dictionary<int, bool> ground = new();
        internal MovePreparation(WorldState source, UnitState unit)
        {
            Source = source; UnitId = unit.Id; Map = new(source.Width, source.Height);
            Air = WorldUnitLayers.Air(source, unit); OriginNeighbors = Map.Within(unit.Cell, 1, true).ToArray();
            queries = PlanningScope.Queries(source);
            if (queries == null) fallback = WorldUnitLayers.Surface(source).Where(u => u.Id != unit.Id).Select(u => u.Cell).ToHashSet();
            RuleMetrics.Count("ai.candidateCommon.prepared");
        }
        internal bool OtherGroundUnitAt(int cell)
        {
            if (ground.TryGetValue(cell, out bool occupied))
            { RuleMetrics.Count("ai.candidateCommon.occupancyReuse"); return occupied; }
            occupied = queries == null ? fallback!.Contains(cell)
                : queries.Occupants.TryGetValue(cell, out var local)
                    && local.Any(other => other.Id != UnitId && WorldUnitLayers.GroundAt(Source, other.Combatant.Profile, cell));
            ground.Add(cell, occupied); return occupied;
        }
    }

    private static WorldChange MoveCore(WorldState state, long expectedRevision, string unitId, int destination,
        WorldMoveRules? configuration, IReadOnlyDictionary<int, ReachableCell>? range = null, bool projection = false,
        bool candidateSnapshot = false, MovePreparation? preparation = null)
    {
        var faction = Ready(state, expectedRevision);
        var unit = RoundPlanningContext.Current != null && PlanningScope.Queries(state) is { } queries
            ? queries.Units.GetValueOrDefault(unitId) : state.Units.SingleOrDefault(u => u.Id == unitId);
        var rules = configuration ?? new();
        if (rules.PlayerCamp != null && string.IsNullOrWhiteSpace(rules.PlayerCamp)
            || rules.Victory.RoundLimit < 1 || !Enum.IsDefined(typeof(ObjectiveUnitOwnership), rules.Victory.UnitObjectiveOwnership)
            || rules.NeutralCamps.Any(string.IsNullOrWhiteSpace))
            throw new RuleViolation("move.configuration", "Invalid movement victory configuration");
        if (unit == null || unit.Owner != faction.Id || unit.RemainingMovement < 1 || unit.Morale.Effective == -3)
            throw new RuleViolation("move.unit", "Unit is unavailable for movement");
        if (preparation != null && (!ReferenceEquals(preparation.Source, state) || preparation.UnitId != unitId))
            throw new InvalidOperationException("Candidate preparation belongs to another source");
        var map = preparation?.Map ?? new HexMap(state.Width, state.Height);
        map.Check(destination);
        if (destination == unit.Cell || !WorldUnitLayers.HasSpace(state, unit.Combatant.Profile, unit.Owner, destination, unit.Id))
            throw new RuleViolation("move.destination", "Destination is occupied or unchanged");
        if (!(range ?? MovementRange(state, unit, rules)).TryGetValue(destination, out var reachable))
            throw new RuleViolation("move.unreachable", "No affordable legal route to destination");
        bool air = preparation?.Air ?? WorldUnitLayers.Air(state, unit);
        bool groundAtDestination = WorldUnitLayers.GroundAt(state, unit.Combatant.Profile, destination);
        var occupancyQueries = PlanningScope.Queries(state);
        HashSet<int>? fallbackOccupied = occupancyQueries == null
            ? WorldUnitLayers.Surface(state).Where(u => u.Id != unitId).Select(u => u.Cell).ToHashSet() : null;
        bool OtherGroundUnitAt(int cell)
        {
            if (preparation != null) return preparation.OtherGroundUnitAt(cell);
            if (occupancyQueries == null) return fallbackOccupied!.Contains(cell);
            RuleMetrics.Count("movement.ownership.localOccupancyQueries");
            if (!occupancyQueries.Occupants.TryGetValue(cell, out var local)) return false;
            foreach (var other in local)
                if (other.Id != unitId && WorldUnitLayers.GroundAt(state, other.Combatant.Profile, cell)) return true;
            return false;
        }
        var ownership = MovementOwnership.Move(state, map, OtherGroundUnitAt,
            reachable.Path, faction.Id, rules.Territory, capture: !air, captureLanding: air && groundAtDestination);
        var claimed = ownership.Cells;
        var moved = unit with
        {
            Cell = destination, MovedThisTurn = true, RemainingMovement = rules.SpendAllMovement ? 0 : Math.Max(0, reachable.Remaining),
            Burning = claimed[destination].Terrain.Sea && (unit.Combatant.Profile.Category == "naval" || unit.Transport) ? unit.Burning : 0,
            Combatant = unit.Combatant with { AtSea = !air && claimed[destination].Terrain.Sea, BuildingKind = groundAtDestination ? claimed[destination].BuildingKind : null }
        };
        var notices = new List<WorldNotice> { new("unit.moved", unitId, destination) };
        foreach (int i in ownership.Changed) notices.Add(new("cell.owner_changed", i.ToString()));
        var next = projection || RoundPlanningContext.Current != null
            ? PlanningScope.ProjectMovement(state, unit, destination, moved.RemainingMovement, claimed, ownership)
            : state with { Cells = claimed, Units = FrozenWorldUnits.Replace(state.Units, unitId, moved),
                Revision = checked(state.Revision + 1) };
        next = CommandOrders.SitesChanged(state, next);
        if (rules.Extensions?.OrdersEnabled == true) next = CommandOrders.AfterMovement(state, next, unit, reachable.Path, rules.Extensions);
        next = ScenarioBattleFacts.Captured(state, next, faction.Id, ownership.Changed);
        next = DemandDiplomacy.Captured(state, next, faction.Id, ownership.Changed);
        var treasury = CapitalTreasury.Captured(state, next, faction.Id, ownership.Changed);
        next = treasury.State; notices.AddRange(treasury.Notices);
        if (!projection && !candidateSnapshot)
        {
            if (PlanningScope.CanRetainOwnedState(state, rules.Extensions) && PlanningScope.CanQuery(rules)
                && (rules.Victory.Scripts == null || rules.Victory.Scripts.SupportsImmutableWorldCells))
                RuleMetrics.Count("action.move.ownedCopyAvoided");
            else using (RuleMetrics.Measure("action.move.copy")) next = next.Copy();
        }
        next.Validate();
        var previousOwners = ownership.Changed
            .Select(i => state.Cells[i].Owner).Where(id => id != null && id != faction.Id).Distinct().ToArray();
        foreach (string? owner in previousOwners)
        {
            var victim = next.Factions.Single(f => f.Id == owner);
            if (victim.Defeated) continue;
            if (!FactionSurvival.Defeated(next, victim)) continue;
            var surrendered = WorldEvents.Surrender(next, victim.Id, faction.Id);
            next = surrendered.State;
            notices.AddRange(surrendered.Notices);
        }
        // Moving changes the flanking/surrounding situation at both ends of the route.
        var moraleCells = (preparation?.OriginNeighbors ?? map.Within(unit.Cell, 1, true))
            .Concat(map.Within(destination, 1, true)).ToHashSet();
        next = WorldDeaths.RefreshMorale(next, rules.NeutralCamps, moraleCells);
        if (rules.Extensions != null)
        {
            next = rules.Extensions.Dispatch(next, "unit.move_end", unitId, new Ew4Random(next.RandomState));
            if (state.Cells[destination].Owner != next.Cells[destination].Owner)
                next = rules.Extensions.Dispatch(next, "unit.captured", unitId, new Ew4Random(next.RandomState));
        }
        var scenarioEvents = ScenarioRules.Evaluate(next, rules.Extensions?.Scripts);
        next = scenarioEvents.State; notices.AddRange(scenarioEvents.Notices);
        if (rules.PlayerCamp != null && next.Outcome == BattleOutcome.Continue && (next.ScenarioEvents.Count == 0 || next.PendingDialogue == null))
        {
            next = WorldVictory.Resolve(next, rules.PlayerCamp, rules.Victory, rules.NeutralCamps);
            if (next.Outcome != BattleOutcome.Continue)
            {
                notices.Add(new("battle.finished", next.Outcome.ToString()));
            }
        }
        bool scenarioChecked = scenarioEvents.Notices.Count == 0 && ReferenceEquals(next, scenarioEvents.State);
        string? previous = state.Cells[destination].Owner, current = next.Cells[destination].Owner;
        if (next.Phase != TurnPhase.Finished && previous != null && current != null && previous != current)
        {
            var events = WorldEvents.DuringAction(next, new(TriggerKind.CellCaptured, Cell: destination, PreviousOwner: previous, NewOwner: current));
            scenarioChecked = scenarioChecked && events.Notices.Count == 0
                && events.State.TriggeredEvents.SequenceEqual(next.TriggeredEvents);
            next = events.State; notices.AddRange(events.Notices);
        }
        var provocation = WorldProvocations.Captured(state, next, destination);
        scenarioChecked = scenarioChecked && ReferenceEquals(provocation.State, next);
        next = provocation.State; notices.AddRange(provocation.Notices);
        next = PlanningScope.WithRevision(next, checked(state.Revision + 1));
        next.Validate();
        return new(next, notices)
        {
            Movements = new[] { new WorldMovement(unitId, reachable.Path) },
            ScenarioCheckedState = !projection && scenarioChecked ? next : null
        };
    }

    public static WorldChange RelocateAndRecruit(WorldState state, long expectedRevision, string unitId, int destination,
        string recruitedUnitId, RecruitmentOffer offer, WorldMoveRules? rules = null)
    {
        var faction = Ready(state, expectedRevision);
        var unit = state.Units.SingleOrDefault(u => u.Id == unitId);
        if (unit == null || unit.Owner != faction.Id) throw new RuleViolation("recruit.relocation_unit", "Recruitment relocation requires an owned unit");
        int origin = unit.Cell;
        var moved = Move(state, expectedRevision, unitId, destination, rules);
        var recruited = Recruit(moved.State, moved.State.Revision, origin, recruitedUnitId, offer, rules?.Extensions);
        var next = recruited.State with { Revision = checked(state.Revision + 1) };
        next.Validate();
        return new(next, moved.Notices.Concat(recruited.Notices).ToArray()) { Movements = moved.Movements };
    }

    public static IReadOnlyDictionary<int, ReachableCell> Reachable(WorldState state, string unitId, WorldMoveRules? configuration = null)
    {
        state.Validate();
        var unit = state.Units.SingleOrDefault(u => u.Id == unitId)
            ?? throw new RuleViolation("movement.unit", "Unknown unit");
        if (unit.RemainingMovement < 1 || unit.Morale.Effective == -3)
            return new Dictionary<int, ReachableCell>();
        return MovementRange(state, unit, configuration ?? new());
    }

    internal static IReadOnlyDictionary<int, ReachableCell> MovementRange(WorldState state, UnitState unit, WorldMoveRules rules)
        => MovementRange(state, unit, rules, MovementContext(state, unit, rules));

    private static IReadOnlyDictionary<int, ReachableCell> MovementRange(WorldState state, UnitState unit, WorldMoveRules rules,
        (MovementCell[] Cells, MovementActor Actor) context)
    {
        var search = WorldUnitLayers.Air(state, unit) ? rules.Search with { AllowFirstStepOverdraw = false, AllowOverdrawnEntry = false } : rules.Search;
        var map = new HexMap(state.Width, state.Height);
        var round = RoundPlanningContext.Current;
        IReadOnlyDictionary<int, ReachableCell> range;
        if (round?.SharedNavigationReads.TryRange(map, context.Cells, unit.Cell, context.Actor, search, out var shared) == true)
        { range = shared; RuleMetrics.Count("ai.roundJob.candidateSharedRanges"); }
        else range = round != null ? round.Navigation.Reachable(map, context.Cells, unit.Cell, context.Actor, search)
            : Movement.Reachable(map, context.Cells, unit.Cell, context.Actor, search);
        return rules.Extensions?.OrdersEnabled == true ? CommandOrders.FilterMovement(state, unit, range, rules.Extensions) : range;
    }

    public static IReadOnlyCollection<string> MovableUnits(WorldState state, string owner, WorldMoveRules configuration)
    {
        using var diagnostic = RuleMetrics.Measure("navigation.movableUnits");
        if (WorldUnitLayers.Enabled(state))
        {
            // These base maps belong to this read-only query only. Per-unit budgets,
            // origin effects and command grants are applied after looking up the base.
            var contexts = new NavigationMovementContexts(state);
            return state.Units.Where(u => u.Owner == owner && u.Combatant.Health > 0
                && (u.Combatant.Profile.Category != "fort" || WorldUnitLayers.Air(state, u)) && u.RemainingMovement > 0
                && u.Morale.Effective != -3 && u.Combatant.ConstructionTurns == 0
                && MovementRange(state, u, configuration, contexts.For(u, configuration)).Keys.Any(cell => cell != u.Cell
                    && WorldUnitLayers.HasSpace(state, u.Combatant.Profile, owner, cell, u.Id))).Select(u => u.Id).ToArray();
        }
        var units = state.Units.Where(u => u.Owner == owner && u.Combatant.Health > 0
            && u.Combatant.Profile.Category != "fort" && u.RemainingMovement > 0
            && u.Morale.Effective != -3 && u.Combatant.ConstructionTurns == 0).ToArray();
        if (units.Length == 0) return Array.Empty<string>();
        var context = MovementContext(state, units[0]);
        var occupied = state.Units.Select(u => u.Cell).ToHashSet();
        var map = new HexMap(state.Width, state.Height);
        var result = new List<string>();
        foreach (var unit in units)
        {
            var actor = MovementActorFor(unit, context.Actor.Camp);
            if (SkillPresets.IgnoreRivers(unit.Combatant, configuration.Extensions)) actor = actor with { IgnoreRivers = true };
            if (configuration.Extensions != null)
            {
                int budget = Math.Max(configuration.Extensions.MovementBudget(unit.Combatant),unit.ExtensionMovementLimit??0);
                actor = actor with { FullBudget = budget, Remaining = Math.Min(unit.RemainingMovement, budget) };
            }
            actor = Movement.AtOrigin(actor, context.Cells[unit.Cell]);
            bool open = false, throughOccupied = false;
            if (actor.Remaining <= 0) continue;
            for (int direction = 0; direction < 6; direction++)
            {
                int next = map.Neighbor(unit.Cell, direction);
                if (next < 0) continue;
                int? cost = Movement.EntryCost(context.Cells[unit.Cell], context.Cells[next], (direction + 3) % 6, actor, configuration.Search);
                if (!Movement.CanEnter(cost, actor.Remaining, true, configuration.Search)) continue;
                if (!occupied.Contains(next)) { open = true; break; }
                throughOccupied = true;
            }
            // Usually a single legal step proves availability. Search only when allies may block the first landing.
            if (open || throughOccupied && Movement.Reachable(map, context.Cells, unit.Cell, actor, configuration.Search)
                .Keys.Any(cell => !occupied.Contains(cell))) result.Add(unit.Id);
        }
        return result;
    }

    private sealed class NavigationMovementContexts(WorldState state)
    {
        private readonly Dictionary<(string Owner, int Layers, int AirCost), (MovementCell[] Cells, string Camp)> maps = new();

        internal (MovementCell[] Cells, MovementActor Actor) For(UnitState unit, WorldMoveRules rules)
        {
            bool air = WorldUnitLayers.Air(state, unit);
            int mask = 0;
            foreach (string layer in WorldUnitLayers.Occupies(state, unit.Combatant.Profile)) mask |= layer == "air" ? 2 : 1;
            int airCost = air ? state.UnitLayers!.Profiles[unit.Combatant.Profile.Id].MovementCost : 0;
            var key = (unit.Owner, mask, airCost);
            if (!maps.TryGetValue(key, out var prepared))
            {
                var context = MovementContext(state, unit);
                prepared = (context.Cells, context.Actor.Camp);
                maps.Add(key, prepared);
                RuleMetrics.Count("navigation.baseMaps");
            }
            var actor = MovementActorFor(unit, prepared.Camp);
            if (air) actor = actor with { Category = "layer.air", Transport = false, Geography = false };
            if (rules.Extensions != null)
            {
                int budget = Math.Max(rules.Extensions.MovementBudget(unit.Combatant), unit.ExtensionMovementLimit ?? 0);
                actor = actor with { FullBudget = budget, Remaining = Math.Min(unit.RemainingMovement, budget) };
            }
            RuleMetrics.Count("navigation.unitsSearched");
            return CommandOrders.MovementContext(state, unit, (prepared.Cells, actor), rules.Extensions);
        }
    }

    private static MovementActor MovementActorFor(UnitState unit, string camp) => new()
    {
        Category = unit.Combatant.Profile.Category, Camp = camp, Transport = unit.Transport,
        Geography = unit.Combatant.Geography || unit.Combatant.IgnoreTerrain || unit.Combatant.Has(Ew4Combat.Skill(1)),
        FullBudget = Math.Max(unit.ExtensionMovementLimit ?? unit.Combatant.Profile.Movement, unit.RemainingMovement), Remaining = unit.RemainingMovement
    };

    internal static (MovementCell[] Cells, MovementActor Actor) MovementContext(WorldState state, UnitState unit, WorldMoveRules? rules = null)
    {
        bool air = WorldUnitLayers.Air(state, unit);
        var queries = PlanningScope.Queries(state);
        var prepared = queries == null ? PrepareMovementMap(state, unit)
            : WorldUnitLayers.Enabled(state) ? queries.LayeredMovement(unit) : queries.Movement(unit.Owner);
        var actor = MovementActorFor(unit, prepared.Camp);
        if (air) actor = actor with { Category = "layer.air", Transport = false, Geography = false };
        if (rules?.Extensions != null)
        {
            int budget = Math.Max(rules.Extensions.MovementBudget(unit.Combatant),unit.ExtensionMovementLimit??0);
            actor = actor with { FullBudget = budget, Remaining = Math.Min(unit.RemainingMovement, budget) };
        }
        // Keep the land budget here; Reachable alone applies the sea-origin cap.
        return CommandOrders.MovementContext(state, unit, (prepared.Cells, actor), rules?.Extensions);
    }

    internal static (MovementCell[] Cells, string Camp) PrepareMovementMap(WorldState state, UnitState unit)
    {
        using var diagnostic = RuleMetrics.Measure("navigation.prepareMap");
        var campIndex = state.Factions.ToDictionary(f => f.Id, f => f.Camp, StringComparer.Ordinal);
        if (state.DiplomaticRelations.Count > 0)
            campIndex = state.Factions.ToDictionary(f => f.Id, f => WorldDiplomacy.Allied(state, unit.Owner, f.Id) ? "allied" : "other", StringComparer.Ordinal);
        bool air = WorldUnitLayers.Air(state, unit);
        var occupied = state.Units.Where(u => WorldUnitLayers.Same(state, unit, u)).GroupBy(u => u.Cell).ToDictionary(g => g.Key,
            g => campIndex[(g.FirstOrDefault(u => campIndex[u.Owner] != campIndex[unit.Owner]) ?? g.First()).Owner]);
        int airCost = air && state.UnitLayers!.Profiles.TryGetValue(unit.Combatant.Profile.Id, out var airPolicy) ? airPolicy.MovementCost : 1;
        var template = state.Cells is FrozenWorldCells frozen ? frozen.MovementTemplate(air, airCost)
            : BuildMovementTemplate(state, air, airCost);
        // Terrain transforms do not depend on unit placement. Copy the cached
        // dense template with a bulk array copy, then patch only occupied cells.
        var cells = (MovementCell[])template.Clone();
        foreach (var (cell, camp) in occupied)
            if (cells[cell].OccupantCamp != camp) cells[cell] = cells[cell] with { OccupantCamp = camp };
        RuleMetrics.Count("navigation.preparedMaps");
        RuleMetrics.Count("navigation.occupancyPatches", occupied.Count);
        RuleMetrics.Count("navigation.terrainCellLoopsAvoided", Math.Max(0, cells.Length - occupied.Count));
        return (cells, campIndex[unit.Owner]);
    }

    private static MovementCell[] BuildMovementTemplate(WorldState state, bool air, int airCost)
    {
        var cells = new MovementCell[state.Cells.Count];
        for (int i = 0; i < cells.Length; i++)
        {
            var terrain = state.Cells[i].Terrain;
            cells[i] = air
                ? terrain with { OccupantCamp = null, Barrier = TerrainBarrier.None, Sea = false,
                    TerrainCost = airCost, MinimumEntryCost = 0, RiverEdges = 0, BridgeEdges = 0, BlockedSeaEdges = 0 }
                : terrain.OccupantCamp == null ? terrain : terrain with { OccupantCamp = null };
        }
        return cells;
    }
}
