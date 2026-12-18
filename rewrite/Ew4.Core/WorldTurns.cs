using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public sealed record BuildingTurnRule(string Kind, int Level, Resources Income, int Healing = 0, bool ClaimsNeighbors = false);
public sealed record BuildingIncomeOverride(string Kind, long? Money = null, long? Industry = null, long? Food = null);
public enum RoundEventTiming { BeforeFaction, AfterFaction, Disabled }
public sealed record WorldTurnRules
{
    public RuleEventBus? Extensions { get; init; }
    public IReadOnlyList<BuildingTurnRule> Buildings { get; init; } = Array.Empty<BuildingTurnRule>();
    public IReadOnlyDictionary<int, BuildingIncomeOverride> SiteIncomeOverrides { get; init; } = new Dictionary<int, BuildingIncomeOverride>();
    public IReadOnlyDictionary<string, int> VeterancyHealing { get; init; } = new Dictionary<string, int>();
    public SiteEndRules Settlement { get; init; } = new();
    public long? ResourceCap { get; init; }
    public string? PlayerCamp { get; init; }
    public VictoryRules Victory { get; init; } = new();
    public IReadOnlyCollection<string> NeutralCamps { get; init; } = Array.Empty<string>();
    public RoundEventTiming RoundEvents { get; init; } = RoundEventTiming.BeforeFaction;

    public void Validate()
    {
        if (ResourceCap < 0 || (PlayerCamp != null && string.IsNullOrWhiteSpace(PlayerCamp)) || Victory.RoundLimit < 1
            || !Enum.IsDefined(typeof(ObjectiveUnitOwnership), Victory.UnitObjectiveOwnership)
            || !Enum.IsDefined(typeof(RoundEventTiming), RoundEvents)
            || NeutralCamps.Any(string.IsNullOrWhiteSpace)
            || Buildings.GroupBy(b => (b.Kind, b.Level)).Any(g => g.Count() > 1)
            || Buildings.Any(b => string.IsNullOrWhiteSpace(b.Kind) || b.Level < 0 || b.Healing < 0)
            || SiteIncomeOverrides.Any(p => p.Key < 0 || string.IsNullOrWhiteSpace(p.Value.Kind)
                || p.Value.Money < 0 || p.Value.Industry < 0 || p.Value.Food < 0)
            || VeterancyHealing.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value < 0))
            throw new RuleViolation("turn.configuration", "Invalid world turn rules");
        foreach (var building in Buildings) building.Income.Validate();
        // Validate every settlement option before any faction is allowed to act.
        TurnSettlement.ValidateRules(Settlement);
    }

    internal BuildingTurnRule? Building(CellState cell) => cell.BuildingKind == null ? null
        : Buildings.SingleOrDefault(b => b.Kind == cell.BuildingKind && b.Level == cell.BuildingLevel)
            ?? throw new RuleViolation("turn.building_definition", "Building level is missing from turn rules");

    internal Resources Income(CellState cell, int cellId)
    {
        var income = cell.IncomeOverride ?? Building(cell)?.Income ?? new Resources(0, 0, 0);
        if (cell.IncomeOverride == null && SiteIncomeOverrides.TryGetValue(cellId, out var specific) && specific.Kind == cell.BuildingKind)
            income = new(specific.Money ?? income.Money, specific.Industry ?? income.Industry, specific.Food ?? income.Food);
        if (cell.BuildingKind != null && cell.IncomeAdjustment is { } adjustment && adjustment.Kind == cell.BuildingKind)
            income = new(adjustment.Money ?? income.Money, adjustment.Industry ?? income.Industry, adjustment.Food ?? income.Food);
        return income;
    }
}

public static class WorldTurns
{
    public const string OpeningHandoffKey = "scenario/player_control.opening_handoff";

    public static WorldChange CompleteOpeningHandoff(WorldState state, WorldTurnRules rules)
    {
        if (state.ExtensionState.GetValueOrDefault(OpeningHandoffKey) != 1 || state.PendingDialogue != null
            || state.Phase != TurnPhase.Active) return new(state, Array.Empty<WorldNotice>());
        string target = state.ScenarioPlayerFaction!;
        if (state.Factions.Single(f => f.Id == target).TurnSummary != null || target == state.ActiveFaction)
            throw new RuleViolation("scenario.opening_turn", "Opening handoff is no longer valid");
        // Settle the old turn normally, then give the new army its first turn.
        // Other countries keep their relative order; no intervening AI actions run.
        var ordered = state.Factions.Where(f => f.Id != target).ToList();
        ordered.Insert(ordered.FindIndex(f => f.Id == state.ActiveFaction) + 1, state.Factions.Single(f => f.Id == target));
        var counters = state.ExtensionState.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        counters[OpeningHandoffKey] = 0;
        var prepared = state with { Factions = ordered.ToArray(), ExtensionState = counters };
        return EndTurn(prepared, prepared.Revision, rules);
    }
    private static void CheckRevision(WorldState state, long expectedRevision)
    {
        state.Validate();
        if (state.Revision != expectedRevision) throw new RuleViolation("action.stale", "Turn command uses a stale revision");
        if (state.Phase == TurnPhase.Finished) throw new RuleViolation("turn.finished", "Battle has already ended");
    }

    public static WorldChange EndTurn(WorldState state, long expectedRevision, WorldTurnRules rules)
    {
        using var attribution = RuleMetrics.Attribute("turn");
        CheckRevision(state, expectedRevision); rules.Validate();
        if (state.Phase != TurnPhase.Active) throw new RuleViolation("turn.phase", "Faction turn has not started");
        if (state.PendingDialogue != null) throw new RuleViolation("action.dialogue_pending", "A dialogue is waiting");
        if (state.Factions.Single(f => f.Id == state.ActiveFaction).Defeated)
            throw new RuleViolation("action.defeated", "Active faction has been defeated");
        var notices = new List<WorldNotice>();
        bool retain = PlanningScope.CanRetainOwnedState(state, rules.Extensions)
            && (rules.Victory.Scripts == null || rules.Victory.Scripts.SupportsPlanningQueries && rules.Victory.Scripts.SupportsImmutableWorldCells);
        var ending = retain ? state : state.Copy();
        if (retain) RuleMetrics.Count("execution.turn.ownedCopyAvoided");
        if (ending.Factions.Single(f => f.Id == ending.ActiveFaction).PlayerAi is { AutoBattle: true } automatic)
            ending = ending with { Factions = ending.Factions.Select(f => f.Id == ending.ActiveFaction ? f with {
                PlayerAi = automatic with { AutoBattleTurnInProgress = true } } : f).ToArray() };
        var next = EndFaction(ending, rules, notices);
        next = Continue(next with { Phase = TurnPhase.EndFactionEvents }, rules, notices);
        return Commit(state, next, notices);
    }

    private static WorldState Advance(WorldState state, List<WorldNotice> notices)
    {
        if (state.Factions.All(f => f.Defeated))
        {
            notices.Add(new("battle.finished", BattleOutcome.Defeat.ToString()));
            return state with { Outcome = BattleOutcome.Defeat, Phase = TurnPhase.Finished };
        }
        var next = state;
        if (state.Factions.Single(f => f.Id == state.ActiveFaction).PlayerAi is { EndingTurn: true } control)
            next = next with { Factions = next.Factions.Select(f => f.Id == state.ActiveFaction ? f with {
                PlayerAi = control with { EndingTurn = false, Queue = Array.Empty<string>(), Steps = 0 } } : f).ToArray() };
        int current = next.Factions.ToList().FindIndex(f => f.Id == next.ActiveFaction), selected = current;
        bool wrapped = false;
        for (int step = 1; step <= next.Factions.Count; step++)
        {
            selected = (current + step) % next.Factions.Count;
            wrapped |= selected == 0;
            if (!next.Factions[selected].Defeated) break;
        }
        next = next with { ActiveFaction = next.Factions[selected].Id, Round = wrapped ? checked(next.Round + 1) : next.Round,
            Phase = wrapped ? TurnPhase.RoundEvents : TurnPhase.StartFaction };
        if (next.Factions[selected].PlayerAi is { AutoBattleTurnInProgress: true } returning)
            next = next with { Factions = next.Factions.Select(f => f.Id == next.ActiveFaction ? f with {
                PlayerAi = PlayerAi.CompleteAutoBattleTurn(returning) } : f).ToArray() };
        if (wrapped) notices.Add(new("round.started", next.ScenarioId, next.Round));
        return next;
    }

    public static WorldChange Resume(WorldState state, long expectedRevision, WorldTurnRules rules, string? dialogue = null)
    {
        CheckRevision(state, expectedRevision); rules.Validate();
        if (state.Phase == TurnPhase.Active) throw new RuleViolation("turn.phase", "No turn transition is pending");
        var next = state.Copy();
        var notices = new List<WorldNotice>();
        if (next.PendingDialogue != null)
        {
            if (dialogue == null) throw new RuleViolation("action.dialogue_pending", "A dialogue is waiting");
            next = WorldEvents.Acknowledge(next, dialogue);
            notices.Add(new("dialogue.acknowledged", dialogue));
        }
        else if (dialogue != null) throw new RuleViolation("event.dialogue_mismatch", "No dialogue is waiting");
        return Commit(state, Continue(next, rules, notices), notices);
    }

    public static WorldChange RecoverDefeatedFaction(WorldState state, WorldTurnRules rules)
    {
        if (state.Phase != TurnPhase.Active || !state.Factions.Single(f => f.Id == state.ActiveFaction).Defeated)
            return new(state, Array.Empty<WorldNotice>());
        state.Validate(); rules.Validate();
        var notices = new List<WorldNotice>();
        // The action has already settled; do not run this faction's end-turn effects again.
        var next = state.Copy() with { Phase = TurnPhase.EndFactionEvents };
        return Commit(state, Continue(next, rules, notices), notices);
    }

    private static WorldChange Commit(WorldState before, WorldState next, List<WorldNotice> notices)
    {
        next = PlanningScope.WithRevision(next, checked(before.Revision + 1));
        next.Validate();
        return new(next, notices);
    }

    private static WorldState Continue(WorldState state, WorldTurnRules rules, List<WorldNotice> notices)
    {
        WorldState Events(WorldState world)
        {
            using var eventsTiming = RuleMetrics.Measure("turn.events");
            var events = ScenarioRules.Evaluate(world, rules.Extensions?.Scripts);
            notices.AddRange(events.Notices); return events.State;
        }
        state = Events(state);
        if (state.Phase == TurnPhase.Active && state.Factions.Single(f => f.Id == state.ActiveFaction).Defeated)
            state = state with { Phase = TurnPhase.EndFactionEvents };
        if (state.PendingDialogue != null || state.Phase == TurnPhase.Finished) return state;
        if (state.Phase == TurnPhase.EndFactionEvents)
        {
            if (rules.PlayerCamp != null && state.Factions.Single(f => f.Id == state.ActiveFaction).Defeated)
            {
                state = WorldVictory.Resolve(state, rules.PlayerCamp, rules.Victory, rules.NeutralCamps);
                if (state.Outcome != BattleOutcome.Continue)
                {
                    notices.Add(new("battle.finished", state.Outcome.ToString()));
                    return state;
                }
            }
            state = Advance(state, notices);
            if (state.Phase == TurnPhase.Finished) return state;
            state = Events(state);
            if (state.PendingDialogue != null || state.Phase == TurnPhase.Finished) return state;
        }
        if (state.Phase == TurnPhase.RoundEvents)
        {
            if (rules.RoundEvents == RoundEventTiming.BeforeFaction)
            {
                var events = WorldEvents.Process(state, TriggerKind.Round);
                state = events.State; notices.AddRange(events.Notices);
                if (state.PendingDialogue != null) return state;
            }
            state = state with { Phase = TurnPhase.StartFaction };
        }
        if (rules.PlayerCamp != null)
        {
            state = WorldVictory.Resolve(state, rules.PlayerCamp, rules.Victory, rules.NeutralCamps);
            if (state.Outcome != BattleOutcome.Continue)
            {
                notices.Add(new("battle.finished", state.Outcome.ToString()));
                return state;
            }
        }
        if (state.Phase == TurnPhase.StartFaction)
        {
            state = StartFaction(state, rules, notices);
            if (rules.RoundEvents == RoundEventTiming.AfterFaction)
                state = state with { Phase = TurnPhase.StartFactionEvents };
        }
        if (state.Phase == TurnPhase.StartFactionEvents)
        {
            var events = WorldEvents.Process(state, TriggerKind.Round);
            state = events.State; notices.AddRange(events.Notices);
            if (state.PendingDialogue != null) return state;
            state = state with { Phase = TurnPhase.Active };
        }
        state = Events(state);
        if (state.Phase == TurnPhase.Active && state.Factions.Single(f => f.Id == state.ActiveFaction).Defeated)
            state = state with { Phase = TurnPhase.EndFactionEvents };
        if (state.PendingDialogue != null || state.Phase == TurnPhase.Finished) return state;
        if (rules.PlayerCamp != null)
        {
            state = WorldVictory.Resolve(state, rules.PlayerCamp, rules.Victory, rules.NeutralCamps);
            if (state.Outcome != BattleOutcome.Continue)
            {
                notices.Add(new("battle.finished", state.Outcome.ToString()));
                return state;
            }
        }
        if (state.Phase == TurnPhase.EndFactionEvents && state.Factions.Single(f => f.Id == state.ActiveFaction).Defeated)
        {
            state = Advance(state, notices);
            return state.Phase == TurnPhase.Finished ? state : Continue(state, rules, notices);
        }
        return state;
    }

    private static WorldState EndFaction(WorldState state, WorldTurnRules rules, List<WorldNotice> notices)
    {
        using var timing = RuleMetrics.Measure("turn.settlement");
        string faction = state.ActiveFaction;
        var indexedQueries = PlanningScope.Queries(state);
        var ownUnits = indexedQueries?.OwnedUnits.GetValueOrDefault(faction) ?? state.Units.Where(u => u.Owner == faction).ToArray();
        bool restoreOwnedUnitOrder = indexedQueries != null;
        var initialCells = state.Cells;
        var initialOwnUnits = ownUnits;
        var sparseCells = RoundPlanningContext.Current?.IndexedFactionSettlement != false ? state.Cells as FrozenWorldCells : null;
        int[] FullSelection()
        {
            var owned = indexedQueries?.OwnedCells.GetValueOrDefault(faction)
                ?? (initialCells is FrozenWorldCells indexed ? indexed.OwnedCells.GetValueOrDefault(faction) : null);
            var selected = owned != null ? new HashSet<int>(owned)
                : initialCells.Select((c, i) => (c, i)).Where(p => p.c.Owner == faction).Select(p => p.i).ToHashSet();
            foreach (var unit in initialOwnUnits) selected.Add(unit.Cell);
            return selected.OrderBy(cell => cell).ToArray();
        }
        int[] selectedCells;
        if (sparseCells != null)
        {
            var selected = new HashSet<int>();
            foreach (int cell in sparseCells.EnvironmentCells)
                if (sparseCells[cell].Owner == faction) selected.Add(cell);
            int environmental = selected.Count;
            // Empty buildings still require a matching turn definition, even
            // when no health/environment work is needed. Include inactive ones.
            foreach (int cell in sparseCells.BuildingsOwnedBy(faction)) selected.Add(cell);
            foreach (var unit in ownUnits) selected.Add(unit.Cell);
            selectedCells = selected.OrderBy(cell => cell).ToArray();
            RuleMetrics.Count("turn.endFaction.environmentSites", environmental);
            RuleMetrics.Count("turn.endFaction.emptyOwnedSitesSkipped", sparseCells.OwnedCellCount(faction)
                - selectedCells.Count(cell => sparseCells[cell].Owner == faction));
        }
        else
        {
            selectedCells = FullSelection();
            RuleMetrics.Count("turn.endFaction.mapCellsScanned", state.Cells.Count);
        }
        RuleMetrics.Count("turn.endFaction.selectedSites", selectedCells.Length);
        var roundContext = RoundPlanningContext.Current;
        var settlementRules = roundContext?.SettlementRules(rules.Settlement) ?? new TurnSettlement.PreparedRules(rules.Settlement);
        var random = new Ew4Random(state.RandomState);
        var sourceCells = state.Cells;
        var touchedCells = new List<int>();
        CellState[]? cells = null;
        var sites = new HexMap(state.Width, state.Height);
        var frozenUnits = state.Units as FrozenWorldUnits;
        var bufferedUnits = frozenUnits == null ? null : new SettlementUnits(frozenUnits);
        IReadOnlyList<UnitState> workingUnits = bufferedUnits ?? state.Units;
        UnitState[]? mutableUnits = null;
        var settlementFaction = state.Factions.Single(f => f.Id == faction);
        IReadOnlyDictionary<string, int> unitSlots = frozenUnits?.SlotIndex
            ?? workingUnits.Select((u, i) => (u.Id, i)).ToDictionary(p => p.Id, p => p.i, StringComparer.Ordinal);
        IReadOnlyDictionary<int, int[]> cellSlotsByCell = frozenUnits?.CellSlotsByCell ?? BuildCellSlots(workingUnits);
        void FlushUnitChanges()
        {
            if (frozenUnits == null)
            { if (!ReferenceEquals(state.Units, workingUnits)) state = state with { Units = workingUnits }; return; }
            if (bufferedUnits!.Changed.Count == 0) return;
            frozenUnits = (FrozenWorldUnits)FrozenWorldUnits.ReplaceMany(frozenUnits, bufferedUnits.Changed.Values);
            state = state with { Units = frozenUnits };
            bufferedUnits = new SettlementUnits(frozenUnits);
            workingUnits = bufferedUnits;
            RuleMetrics.Count("turn.endFaction.unitPageCommits");
        }
        var presetHealing = rules.Extensions?.PresetAurasEnabled == true ? SkillPresets.HealingAuras(state, rules.Extensions) : null;
        int AdjacentHealing(UnitState unit)
        {
            if (WorldUnitLayers.Air(state, unit)) return 0;
            long healing = presetHealing?.GetValueOrDefault(unit.Id) ?? 0;
            foreach (int cell in sites.Within(unit.Cell, 1))
            {
                if (!cellSlotsByCell.TryGetValue(cell, out var slots)) continue;
                foreach (int slot in slots)
                {
                    var healer = workingUnits[slot];
                    if (healer.CommanderId != null && state.Cells[healer.Cell].Terrain.Active
                        && !WorldUnitLayers.Air(state, healer) && WorldDiplomacy.Allied(state, healer.Owner, unit.Owner))
                        healing = checked(healing + healer.Support.AdjacentHealing);
                }
            }
            return checked((int)healing);
        }
        bool deaths = false;
        for (int selectedIndex = 0; selectedIndex < selectedCells.Length; selectedIndex++)
        {
            int cellId = selectedCells[selectedIndex];
            if (settlementFaction.Defeated) break;
            var cell = state.Cells[cellId];
            bool ownsLand = cell.Owner == faction;
            var occupants = cellSlotsByCell.TryGetValue(cellId, out var siteSlots)
                ? siteSlots.Select(slot => workingUnits[slot]).Where(unit => unit.Owner == faction).ToArray()
                : Array.Empty<UnitState>();
            if (restoreOwnedUnitOrder) Array.Sort(occupants, static (first, second) => StringComparer.Ordinal.Compare(first.Id, second.Id));
            if (!ownsLand && occupants.Length == 0) continue;
            var building = rules.Building(cell);
            if (occupants.Length == 0 && cell.Environment == 0) continue;
            RuleMetrics.Count("turn.endFaction.processedSites");
            var result = TurnSettlement.EndSite(new()
            {
                BuildingKind = cell.BuildingKind, BuildingLevel = cell.BuildingLevel, BuildingHealing = building?.Healing ?? 0,
                Environment = cell.Environment, DegradeBuilding = ownsLand, DecayEnvironment = ownsLand,
                Units = occupants.Select(u => new UnitEndInput
                {
                    Id = u.Id, Health = u.Combatant.Health, MaximumHealth = u.Combatant.MaximumHealth, IgnoreSiteEffects = WorldUnitLayers.Air(state, u),
                    ConstructionTurns = u.Combatant.ConstructionTurns, Acted = u.Acted, ForceRecovery = u.ForceRecovery,
                    Shortage = state.Factions.Single(f => f.Id == faction).Shortage,
                    HasCommander = u.CommanderId != null || SkillPresets.FieldHealing(u.Combatant, rules.Extensions) > 0,
                    VeterancyHealing = rules.VeterancyHealing.TryGetValue(u.Veterancy, out int heal) ? heal : 0,
                    FieldHealing = checked(u.Support.FieldHealing + SkillPresets.FieldHealing(u.Combatant, rules.Extensions)),
                    AdjacentHealing = AdjacentHealing(u),
                    TitleHealing = u.Support.TitleHealing,
                    Burning = state.Cells[u.Cell].Terrain.Sea && (u.Combatant.Profile.Category == "naval" || u.Transport) ? u.Burning : 0
                }).ToArray()
            }, random, settlementRules);
            if (cell.Environment != result.Environment || cell.BuildingLevel != result.BuildingLevel)
            {
                var updatedCell = cell with { Environment = result.Environment, BuildingLevel = result.BuildingLevel };
                if (state.Cells is FrozenWorldCells && cells == null)
                {
                    state = state with { Cells = FrozenWorldCells.SetSiteValue(state.Cells, cellId, updatedCell) };
                    sourceCells = state.Cells;
                }
                else
                {
                if (cells == null)
                {
                    cells = state.Cells.ToArray();
                    state = state with { Cells = cells };
                    RuleMetrics.Count("turn.endFaction.cellArrayCopies");
                }
                cells[cellId] = updatedCell;
                touchedCells.Add(cellId);
                }
            }
            state = state with { RandomState = random.State };
            foreach (var end in result.Units)
            {
                if (!unitSlots.TryGetValue(end.Id, out int slot) || slot < 0) continue;
                var unit = workingUnits[slot];
                if (end.Health == 0)
                {
                    notices.Add(new("hazard.unit_lost", unit.Id, unit.Cell));
                    if (PlanningScope.FrozenSnapshots && cells != null)
                        state = state with { Cells = FrozenWorldCells.TakeSiteValues(cells, sourceCells, touchedCells) };
                    FlushUnitChanges();
                    var death = WorldDeaths.Remove(state, unit.Id);
                    state = death.State; notices.AddRange(death.Notices);
                    settlementFaction = state.Factions.Single(f => f.Id == faction);
                    sourceCells = state.Cells; touchedCells.Clear();
                    cells = null;
                    // Death events can transfer factions, remove other units or change support.
                    frozenUnits = state.Units as FrozenWorldUnits;
                    bufferedUnits = frozenUnits == null ? null : new SettlementUnits(frozenUnits);
                    workingUnits = bufferedUnits ?? state.Units;
                    mutableUnits = null;
                    unitSlots = frozenUnits?.SlotIndex
                        ?? workingUnits.Select((u, i) => (u.Id, i)).ToDictionary(p => p.Id, p => p.i, StringComparer.Ordinal);
                    cellSlotsByCell = frozenUnits?.CellSlotsByCell ?? BuildCellSlots(workingUnits);
                    ownUnits = workingUnits.Where(u => u.Owner == faction).ToArray();
                    restoreOwnedUnitOrder = false;
                    random = new Ew4Random(state.RandomState);
                    // A death hook may populate an originally empty later cell.
                    // Resume the original dense candidate universe from this
                    // point, preserving original order and single processing.
                    if (sparseCells != null)
                    {
                        selectedCells = FullSelection();
                        selectedIndex = Array.BinarySearch(selectedCells, cellId);
                        sparseCells = null;
                        RuleMetrics.Count("turn.endFaction.deathSelectionFallbacks");
                    }
                    settlementRules = roundContext?.SettlementRules(rules.Settlement) ?? new TurnSettlement.PreparedRules(rules.Settlement);
                    deaths = true;
                    continue;
                }
                int penalty = WorldUnitLayers.Air(state, unit) ? 0
                    : LocalPenalty(state, sites, cellId, unit.Owner, rules.NeutralCamps, cellSlotsByCell, workingUnits);
                int effective = TurnEconomy.Morale(unit.Morale.Baseline, unit.Morale.Duration, penalty,
                    settlementFaction.Shortage,
                    unit.Support.Logistics || unit.Combatant.FoodExempt || unit.Combatant.Has(Ew4Combat.Skill(22)), unit.Combatant.Has(Ew4Combat.Skill(3)));
                if (unit.Burning == end.Burning && unit.ForceRecovery == end.ForceRecovery && unit.Acted
                    && unit.RemainingMovement == 0 && unit.LocalPenalty == penalty && unit.Morale.Effective == effective
                    && unit.Combatant.Health == end.Health && unit.Combatant.Morale == effective)
                { RuleMetrics.Count("turn.endFaction.unchangedUnits"); continue; }
                var updated = unit with { Burning = end.Burning, ForceRecovery = end.ForceRecovery,
                    Acted = true, RemainingMovement = 0, LocalPenalty = penalty, Morale = unit.Morale with { Effective = effective },
                    Combatant = unit.Combatant with { Health = end.Health, Morale = effective } };
                if (bufferedUnits != null)
                {
                    bufferedUnits.Changed[slot] = updated;
                    RuleMetrics.Count("turn.endFaction.bufferedUnitWrites");
                }
                else
                {
                    if (mutableUnits == null)
                    {
                        mutableUnits = workingUnits.ToArray(); workingUnits = mutableUnits;
                        state = state with { Units = mutableUnits };
                        RuleMetrics.Count("turn.endFaction.unitArrayCopies");
                    }
                    mutableUnits[slot] = updated;
                }
            }
        }
        if (PlanningScope.FrozenSnapshots && cells != null)
            state = state with { Cells = FrozenWorldCells.TakeSiteValues(cells, sourceCells, touchedCells) };
        FlushUnitChanges();
        if (deaths) state = WorldDeaths.RefreshMorale(state, rules.NeutralCamps);
        notices.Add(new("faction.ended", faction));
        state = state with { RandomState = random.State };
        if (rules.Extensions != null)
        {
            var before = state;
            state = rules.Extensions.DispatchFactionTurn(state, faction, "turn.end");
            state = TacticalSkills.EndTurn(state, faction, rules.Extensions);
            state = CommandOrders.EndTurn(state, faction, rules.Extensions);
            state = rules.Extensions.ExpireStatuses(state, faction);
            notices.AddRange(RuleEventBus.ChangeNotices(before, state));
        }
        return state;
    }

    private static Dictionary<int, int[]> BuildCellSlots(IReadOnlyList<UnitState> units) =>
        units.Select((unit, slot) => (unit.Cell, slot)).GroupBy(pair => pair.Cell)
            .ToDictionary(group => group.Key, group => group.Select(pair => pair.slot).ToArray());

    public static int AdjacentHealing(WorldState state, HexMap map, UnitState unit)
    {
        if (WorldUnitLayers.Air(state, unit)) return 0;
        var allies = new HashSet<string>(state.Factions.Where(f => WorldDiplomacy.Allied(state, f.Id, unit.Owner)).Select(f => f.Id), StringComparer.Ordinal);
        long healing = WorldUnitLayers.Surface(state).Where(u => allies.Contains(u.Owner) && state.Cells[u.Cell].Terrain.Active
            && u.CommanderId != null && map.Distance(unit.Cell, u.Cell) == 1)
            .Sum(u => (long)u.Support.AdjacentHealing);
        return checked((int)healing);
    }

    public static Resources SiteIncome(CellState cell, int cellId, WorldTurnRules rules, UnitState? commander)
    {
        var income = rules.Income(cell, cellId);
        return commander?.CommanderId != null ? EconomyProduction.Scale(income, commander.Support.IncomeMultiplier) : income;
    }

    internal static Resources FactionIncome(WorldState state, FactionState faction, WorldTurnRules rules)
    {
        using var timing = RuleMetrics.Measure("turn.start.income");
        var queries = PlanningScope.Queries(state);
        var sparse = RoundPlanningContext.Current?.IndexedFactionSettlement != false ? state.Cells as FrozenWorldCells : null;
        var owned = sparse == null && RoundPlanningContext.Current?.IndexedFactionSettlement != false
            ? queries?.OwnedCells.GetValueOrDefault(faction.Id)
            : null;
        var occupants = queries?.Occupants;
        var fallbackUnits = occupants == null ? state.Units.GroupBy(u => u.Cell).ToDictionary(g => g.Key, g => g.ToArray()) : null;
        int evaluated = 0, emptyZero = 0;
        IEnumerable<Resources> Incomes()
        {
            IEnumerable<int> selected;
            if (sparse != null)
            {
                // All buildings (including zero-income/invalid definitions),
                // custom empty-site income, and occupied sites retain the full
                // formula. Other empty land cannot contribute any income.
                var candidates = new HashSet<int>(sparse.BuildingsOwnedBy(faction.Id));
                candidates.UnionWith(sparse.ExtraIncomeOwnedBy(faction.Id));
                foreach (int cell in rules.SiteIncomeOverrides.Keys)
                    if (cell >= 0 && cell < state.Cells.Count && state.Cells[cell].Owner == faction.Id) candidates.Add(cell);
                foreach (var unit in state.Units)
                    if (state.Cells[unit.Cell].Owner == faction.Id) candidates.Add(unit.Cell);
                selected = candidates.OrderBy(i => i);
                RuleMetrics.Count("turn.income.emptyLandOmitted", sparse.OwnedCellCount(faction.Id) - candidates.Count);
                RuleMetrics.Count("turn.income.sparseCalls");
            }
            else selected = owned ?? Enumerable.Range(0, state.Cells.Count).Where(i => state.Cells[i].Owner == faction.Id);
            foreach (int cellId in selected)
            {
                evaluated++;
                var cell = state.Cells[cellId];
                var basis = rules.Income(cell, cellId);
                IReadOnlyList<UnitState> stationed = occupants?.GetValueOrDefault(cellId)
                    ?? fallbackUnits?.GetValueOrDefault(cellId) ?? Array.Empty<UnitState>();
                // Empty zero-income sites cannot receive stationed-unit income
                // modifiers. Still evaluate their definition/overrides above.
                if (stationed.Count == 0 && basis.Money == 0 && basis.Industry == 0 && basis.Food == 0)
                { emptyZero++; continue; }
                var commander = stationed.FirstOrDefault(unit => unit.CommanderId != null
                    && WorldUnitLayers.GroundAt(state, unit.Combatant.Profile, cellId));
                var income = commander == null ? basis : EconomyProduction.Scale(basis, commander.Support.IncomeMultiplier);
                yield return CommandOrders.Income(state, cellId, basis, income, rules.Extensions);
            }
        }
        var result = EconomyProduction.CalculateIncome(Incomes(), faction.IncomeMultiplier, faction.IncomeBonus);
        RuleMetrics.Count(sparse != null || owned != null ? "turn.income.indexedSites" : "turn.income.mapCellsScanned",
            sparse != null || owned != null ? evaluated : state.Cells.Count);
        RuleMetrics.Count("turn.income.emptyZeroSitesSkipped", emptyZero);
        return WorldArmyCapacity.IsOverLimit(state, faction.Id)
            ? new(result.Money / 2, result.Industry / 2, result.Food / 2) : result;
    }

    internal static long FactionUpkeep(WorldState state, string factionId)
    {
        using var timing = RuleMetrics.Measure("turn.start.upkeep");
        var units = RoundPlanningContext.Current?.IndexedFactionSettlement != false
            ? PlanningScope.Queries(state)?.OwnedUnits.GetValueOrDefault(factionId) ?? state.Units.Where(u => u.Owner == factionId).ToArray()
            : state.Units.Where(u => u.Owner == factionId).ToArray();
        long upkeep = units.Where(u => !u.Support.Logistics && !u.Combatant.FoodExempt
            && !u.Combatant.Has(Ew4Combat.Skill(22))).Sum(u => u.Support.FoodConsumption);
        return WorldArmyCapacity.IsOverLimit(state, factionId) ? checked(upkeep * 2) : upkeep;
    }

    private static WorldState StartFaction(WorldState state, WorldTurnRules rules, List<WorldNotice> notices, bool independent = false)
    {
        using var timing = RuleMetrics.Measure("turn.start");
        var faction = state.Factions.Single(f => f.Id == state.ActiveFaction);
        if (faction.Defeated) throw new RuleViolation("turn.defeated", "Cannot start a defeated faction turn");
        if (faction.AiEarlyStartedRound == state.Round)
        {
            // Global grant expiry stays at this faction's official position.
            // The isolated startup only refreshed its own certified quiet army.
            if (rules.Extensions is { } bus)
            {
                state = TacticalSkills.Prune(state, bus);
                if (bus.OrdersEnabled) state = CommandOrders.Prune(state, bus);
            }
            return state with { Phase = TurnPhase.Active,
                Factions = state.Factions.Select(f => f.Id == faction.Id ? f with { AiEarlyStartedRound = 0 } : f).ToArray() };
        }
        long upkeep = FactionUpkeep(state, faction.Id);
        var income = FactionIncome(state, faction, rules);
        bool openingDebt = faction.Resources.Money < 0 || faction.Resources.Industry < 0 || faction.Resources.Food < 0;
        var economy = TurnEconomy.Start(state.Round, faction.Resources, income, upkeep, rules.ResourceCap, faction.Shortage, openingDebt);
        faction = faction with { Resources = economy.Resources, Shortage = economy.Shortage, TurnUses = new Dictionary<string, int>(),
            TurnSummary = new(state.Round, state.Round == 1 ? new(0, 0, 0) : income, state.Round == 1 ? 0 : upkeep) };
        var map = new HexMap(state.Width, state.Height);
        using var geographyTiming = RuleMetrics.Measure("turn.start.expansionAndCounters");
        // Income uses pre-expansion territory, matching the native start-turn ordering.
        var queries = PlanningScope.Queries(state);
        IReadOnlyList<int>? ownedBeforeExpansion = null;
        if (RoundPlanningContext.Current?.IndexedFactionSettlement != false)
            ownedBeforeExpansion = state.Cells is FrozenWorldCells expansionSites ? expansionSites.BuildingsOwnedBy(faction.Id)
                : queries?.OwnedCells.GetValueOrDefault(faction.Id)
                ?? (state.Cells is FrozenWorldCells indexed ? indexed.OwnedCells.GetValueOrDefault(faction.Id) : null);
        ownedBeforeExpansion ??= Enumerable.Range(0, state.Cells.Count).Where(i => state.Cells[i].Owner == faction.Id).ToArray();
        RuleMetrics.Count("turn.startFaction.expansionCandidates", ownedBeforeExpansion.Count);
        var expansion = ownedBeforeExpansion.Where(i => state.Cells[i].Owner == faction.Id
            && rules.Building(state.Cells[i])?.ClaimsNeighbors == true).ToArray();
        // Both expansion passes observe the same pre-expansion occupancy.
        // Only sites considered for capture need an occupancy query.
        IReadOnlyDictionary<int, int[]>? occupiedSlots = null;
        HashSet<int>? occupiedSurface = null;
        bool Occupied(int cell)
        {
            RuleMetrics.Count("turn.startFaction.occupancyQueries");
            if (state.Units is FrozenWorldUnits frozenUnits)
            {
                occupiedSlots ??= frozenUnits.CellSlotsByCell;
                return occupiedSlots.TryGetValue(cell, out var slots)
                    && slots.Any(slot => WorldUnitLayers.GroundAt(state, state.Units[slot].Combatant.Profile, cell));
            }
            occupiedSurface ??= WorldUnitLayers.Surface(state).Select(u => u.Cell).ToHashSet();
            return occupiedSurface.Contains(cell);
        }
        var centers = expansion.Where(i => state.Cells[i].BuildingKind != "farmland").ToArray();
        var cells = centers.Length == 0 ? state.Cells : JurisdictionClaims.Filter(state,
            TerritoryClaims.Expand(map, state.Cells, centers, Occupied, faction.Id), faction.Id);
        var farms = expansion.Where(i=>state.Cells[i].BuildingKind=="farmland").ToArray();
        if (farms.Length > 0)
            cells = JurisdictionClaims.Filter(state with { Cells=cells },
                TerritoryClaims.Expand(map, cells, farms, Occupied, faction.Id), faction.Id, requireFrontier: true);
        var ownedCells = RoundPlanningContext.Current?.IndexedFactionSettlement != false && cells is FrozenWorldCells frozen
            ? frozen.TurnCounterCells
            : Enumerable.Range(0, cells.Count).Where(i => cells[i].Owner == faction.Id).ToArray();
        RuleMetrics.Count("turn.startFaction.counterCandidates", ownedCells.Count);
        bool pagedReset = PlanningScope.FrozenSnapshots && cells is FrozenWorldCells;
        CellState[]? flatReset = null;
        foreach (int i in ownedCells)
        {
            var cell = cells[i];
            if (cell.Owner != faction.Id) continue;
            if (cell.BuildingUpgradesThisTurn == 0 && cell.BuildingRecruitsThisTurn == 0 && cell.BuildingConstructionTurns == 0) continue;
            var reset = cell with { BuildingUpgradesThisTurn = 0, BuildingRecruitsThisTurn = 0,
                BuildingConstructionTurns = Math.Max(0, cell.BuildingConstructionTurns - 1) };
            if (pagedReset) cells = FrozenWorldCells.SetSiteValue(cells, i, reset);
            else { flatReset ??= cells.ToArray(); flatReset[i] = reset; }
        }
        if (flatReset != null) cells = flatReset;
        geographyTiming?.Dispose();
        using var refreshTiming = RuleMetrics.Measure("turn.start.unitRefresh");
        var expanded = state with { Cells = cells };
        var ownedUnits = FrozenWorldUnits.OwnedBy(expanded.Units, faction.Id).ToArray();
        var startSlots = (expanded.Units as FrozenWorldUnits)?.CellSlotsByCell;
        ILookup<int, string>? occupants = null;
        if (startSlots == null && queries is { Supported: true } && PlanningScope.Queries(expanded) is { } expandedQueries)
        {
            var relevant = ownedUnits.SelectMany(u => map.Within(u.Cell, 1, true)).ToHashSet();
            occupants = relevant.SelectMany(cell => expandedQueries.Occupants.GetValueOrDefault(cell) ?? [])
                .Where(unit => WorldUnitLayers.GroundAt(expanded, unit.Combatant.Profile, unit.Cell))
                .Select(unit => (unit.Cell, unit.Owner)).ToLookup(p => p.Cell, p => p.Owner);
            RuleMetrics.Count("execution.turn.occupancyCandidates", relevant.Count);
        }
        else if (startSlots == null) occupants = WorldUnitLayers.Surface(expanded).ToLookup(u => u.Cell, u => u.Owner);
        IEnumerable<UnitState> RefreshedUnits()
        {
          foreach (var unit in ownedUnits)
          {
            RuleMetrics.Count("execution.turn.refreshedUnits");
            if (startSlots != null) RuleMetrics.Count("turn.startFaction.indexedOccupancyUnits");
            int local = WorldUnitLayers.Air(expanded, unit) ? 0 : startSlots != null
                ? LocalPenalty(expanded, map, unit.Cell, unit.Owner, rules.NeutralCamps, startSlots, expanded.Units, groundOccupancy: true)
                : LocalPenalty(expanded, map, unit.Cell, unit.Owner, rules.NeutralCamps, occupants!);
            var refreshed = UnitLifecycle.Refresh(new()
            {
                Health = unit.Combatant.Health, MaximumHealth = unit.Combatant.MaximumHealth, BaseHealth = unit.Combatant.MaximumHealth,
                BaseMovement = rules.Extensions?.MovementBudget(unit.Combatant) ?? unit.Combatant.Profile.Movement,
                Morale = unit.Morale, LocalPenalty = local, Shortage = faction.Shortage,
                Logistics = unit.Support.Logistics || unit.Combatant.FoodExempt || unit.Combatant.Has(Ew4Combat.Skill(22)), Leadership = unit.Combatant.Has(Ew4Combat.Skill(3)),
                ConstructionTurns = unit.Combatant.ConstructionTurns, Behavior = unit.Behavior, RestoreBehavior = unit.RestoreBehavior,
                BehaviorExpiry = unit.BehaviorExpiry, Round = state.Round
            });
            var control = unit.PlayerControl == null ? null : PlayerAi.Order(unit) with { ActionRound = 0 };
            int? limit = rules.Extensions == null ? null : refreshed.Movement;
            if (unit.RemainingMovement == refreshed.Movement && unit.ExtensionMovementLimit == limit
                && unit.Acted == refreshed.Acted && !unit.MovedThisTurn && !unit.AttackedThisTurn
                && unit.Morale == refreshed.Morale && unit.LocalPenalty == local && unit.PlayerControl == control
                && unit.Behavior == refreshed.Behavior && unit.BehaviorExpiry == refreshed.BehaviorExpiry
                && unit.Combatant.Health == refreshed.Health && unit.Combatant.Morale == refreshed.Morale.Effective
                && unit.Combatant.ConstructionTurns == refreshed.ConstructionTurns
                && unit.Combatant.AtSea == cells[unit.Cell].Terrain.Sea
                && unit.Combatant.BuildingKind == cells[unit.Cell].BuildingKind)
            { RuleMetrics.Count("turn.startFaction.unchangedUnits"); continue; }
            yield return unit with
            {
                RemainingMovement = refreshed.Movement, ExtensionMovementLimit = limit,
                Acted = refreshed.Acted, MovedThisTurn = false, AttackedThisTurn = false, Morale = refreshed.Morale, LocalPenalty = local,
                PlayerControl = control,
                Behavior = refreshed.Behavior, BehaviorExpiry = refreshed.BehaviorExpiry,
                Combatant = unit.Combatant with { Health = refreshed.Health, Morale = refreshed.Morale.Effective,
                    ConstructionTurns = refreshed.ConstructionTurns, AtSea = cells[unit.Cell].Terrain.Sea, BuildingKind = cells[unit.Cell].BuildingKind }
            };
          }
        }
        var units = FrozenWorldUnits.ReplaceMany(expanded.Units, RefreshedUnits());
        refreshTiming?.Dispose();
        notices.Add(new("faction.started", faction.Id));
        state = expanded with { Factions = state.Factions.Select(f => f.Id == faction.Id ? faction : f).ToArray(), Units = units, Phase = TurnPhase.Active };
        if (rules.Extensions != null)
        {
            var before = state;
            using (RuleMetrics.Measure("turn.start.passives"))
                state = rules.Extensions.DispatchFactionTurn(state, faction.Id, "turn.start");
            using (RuleMetrics.Measure("turn.start.tactical"))
                state = TacticalSkills.StartTurn(state, faction.Id, rules.Extensions, pruneGlobal: !independent);
            using (RuleMetrics.Measure("turn.start.orders"))
                state = CommandOrders.StartTurn(state, faction.Id, rules.Extensions, pruneGlobal: !independent);
            using var noticesTiming = RuleMetrics.Measure("turn.start.notices");
            notices.AddRange(RuleEventBus.ChangeNotices(before, state));
        }
        return state;
    }

    // Private working view only. Publish immutable pages before any death or
    // extension callback; adjacent units must observe preceding site updates.
    private sealed class SettlementUnits(IReadOnlyList<UnitState> source) : IReadOnlyList<UnitState>
    {
        internal Dictionary<int, UnitState> Changed { get; } = new();
        public int Count => source.Count;
        public UnitState this[int index] => Changed.TryGetValue(index, out var unit) ? unit : source[index];
        public IEnumerator<UnitState> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal static WorldChange StartIndependentFaction(WorldState state, string owner, WorldTurnRules rules)
    {
        var faction = state.Factions.Single(f => f.Id == owner);
        if (faction.AiEarlyStartedRound == state.Round)
            return new(state with { ActiveFaction = owner }, Array.Empty<WorldNotice>());
        var notices = new List<WorldNotice>();
        var next = StartFaction(state with { ActiveFaction = owner }, rules, notices, independent: true);
        next = next with { Factions = next.Factions.Select(f => f.Id == owner
            ? f with { AiEarlyStartedRound = state.Round } : f).ToArray() };
        return new(next, notices);
    }

    public static int LocalPenalty(WorldState state, HexMap map, int center, string owner, IReadOnlyCollection<string>? neutralCamps = null)
        => LocalPenalty(state, map, center, owner, neutralCamps, WorldUnitLayers.Surface(state).ToLookup(u => u.Cell, u => u.Owner));

    private static int LocalPenalty(WorldState state, HexMap map, int center, string owner, IReadOnlyCollection<string>? neutralCamps,
        IReadOnlyDictionary<int, int[]> slotsByCell, IReadOnlyList<UnitState> units, bool groundOccupancy = false)
    {
        map.Check(center);
        var neighbors = new int[6];
        for (int direction = 0; direction < 6; direction++) neighbors[direction] = map.Neighbor(center, direction);
        bool Hostile(int cell, bool excludeNeutral = false)
        {
            if (cell < 0 || !slotsByCell.TryGetValue(cell, out var slots)) return false;
            foreach (int slot in slots)
            {
                var unit = units[slot];
                if ((groundOccupancy ? WorldUnitLayers.GroundAt(state, unit.Combatant.Profile, cell) : !WorldUnitLayers.Air(state, unit))
                    && !WorldDiplomacy.Allied(state, unit.Owner, owner)
                    && (!excludeNeutral || neutralCamps == null || !WorldDiplomacy.NeutralTo(state, unit.Owner, owner, neutralCamps)))
                    return true;
            }
            return false;
        }
        bool allActiveHostile = true;
        for (int i = 0; i < neighbors.Length; i++)
            if (neighbors[i] >= 0 && state.Cells[neighbors[i]].Terrain.Active && !Hostile(neighbors[i], excludeNeutral: true))
                allActiveHostile = false;
        if (allActiveHostile) return 2;
        for (int direction = 0; direction < 3; direction++)
            if (Hostile(neighbors[direction]) && Hostile(neighbors[direction + 3])) return 1;
        return 0;
    }

    internal static int LocalPenalty(WorldState state, HexMap map, int center, string owner, IReadOnlyCollection<string>? neutralCamps,
        ILookup<int, string> occupants)
    {
        map.Check(center);
        var neighbors = Enumerable.Range(0, 6).Select(direction => map.Neighbor(center, direction)).ToArray();
        // Land ownership can differ from the army occupying it, especially with fixed jurisdictions.
        bool hostile(int cell, bool excludeNeutral = false) => cell >= 0 && occupants[cell].Any(faction =>
            !WorldDiplomacy.Allied(state, faction, owner) && (!excludeNeutral || neutralCamps == null
                || !WorldDiplomacy.NeutralTo(state, faction, owner, neutralCamps)));
        var active = neighbors.Where(i => i >= 0 && state.Cells[i].Terrain.Active).ToArray();
        if (active.All(i => hostile(i, excludeNeutral: true))) return 2;
        for (int direction = 0; direction < 3; direction++)
            if (hostile(neighbors[direction]) && hostile(neighbors[direction + 3])) return 1;
        return 0;
    }
}
