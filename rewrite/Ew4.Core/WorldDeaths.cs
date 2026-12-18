using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

internal sealed record WorldDeathResult(WorldState State, IReadOnlyList<WorldNotice> Notices, bool FactionDefeated);

internal static class WorldDeaths
{
    internal static WorldDeathResult Remove(WorldState state, string unitId, string? successor = null, bool checkSurvival = true)
    {
        var unit = state.Units.Single(u => u.Id == unitId);
        state = CommanderRecords.Observe(state, unit);
        state = ScenarioBattleFacts.Destroyed(state, unit);
        var notices = new List<WorldNotice> { new("unit.destroyed", unitId) };
        var next = state with
        {
            DestroyedScenarioUnits = state.DestroyedScenarioUnits.Append(unit.Id).Distinct(StringComparer.Ordinal).ToArray(),
            DeadScenarioCommanders = unit.CommanderId == null ? state.DeadScenarioCommanders : state.DeadScenarioCommanders.Append(unit.CommanderId).Distinct(StringComparer.Ordinal).ToArray(),
            Units = FrozenWorldUnits.Remove(state.Units, unitId),
            Cells = !WorldUnitLayers.Air(state, unit) && unit.Combatant.Profile.Category == "fort" && successor != null && successor != unit.Owner
                ? JurisdictionClaims.DestroyFort(state, unit.Cell, successor) : state.Cells,
            Commanders = state.Commanders.Select(c => c.Id == unit.CommanderId ? c with { Withdrawn = true } : c).ToArray()
        };
        if (unit.CommanderId != null) notices.Add(new("commander.withdrawn", unit.CommanderId));
        var events = WorldEvents.DuringAction(next, new(TriggerKind.UnitDestroyed, unitId, unit.Cell,
            state.Cells[unit.Cell].Owner, HasCommander: unit.CommanderId != null));
        next = events.State; notices.AddRange(events.Notices);
        bool defeated = false;
        var faction = next.Factions.Single(f => f.Id == unit.Owner);
        if (checkSurvival && !faction.Defeated)
        {
            if (FactionSurvival.Defeated(next, faction))
            {
                string? recipient = successor != null && next.Factions.Any(f => f.Id == successor && !f.Defeated) ? successor : null;
                var transfer = WorldEvents.Surrender(next, unit.Owner, recipient);
                next = transfer.State; notices.AddRange(transfer.Notices); defeated = true;
            }
        }
        var site = next.Cells[unit.Cell];
        if (!WorldUnitLayers.Air(state, unit) && site.Terrain.Sea && site.BuildingKind == null && !WorldUnitLayers.Surface(next).Any(u => u.Cell == unit.Cell))
        {
            var beforeRelease = next;
            var released = new OwnershipBuffer(next.Cells);
            released.SetOwner(unit.Cell, null);
            next = next with { Cells = released.Seal() };
            RoundPlanningContext.Current?.Writes.Sites(beforeRelease, next, unit.Cell);
        }
        return new(next, notices, defeated);
    }

    internal static WorldState RefreshMoraleNear(WorldState state, int changedCell)
    {
        var map = new HexMap(state.Width, state.Height);
        return RefreshMorale(state, state.DiplomacyNeutralCamps, map.Within(changedCell, 1, true).ToHashSet());
    }

    internal static WorldState RefreshMorale(WorldState state, IReadOnlyCollection<string> neutralCamps,
        HashSet<int>? affectedCells = null)
    {
        var map = new HexMap(state.Width, state.Height);
        var queries = RoundPlanningContext.Current != null ? PlanningScope.Queries(state) : null;
        var factions = queries?.Factions ?? state.Factions.ToDictionary(f => f.Id, StringComparer.Ordinal);
        if (queries != null && affectedCells != null)
        {
            var adjacent = affectedCells.SelectMany(cell => map.Within(cell, 1, true)).Distinct();
            var occupied = adjacent.SelectMany(cell => queries.Occupants.GetValueOrDefault(cell) ?? [])
                .Where(unit => WorldUnitLayers.GroundAt(state, unit.Combatant.Profile, unit.Cell)).ToLookup(unit => unit.Cell, unit => unit.Owner);
            var changes = new List<(UnitState Before, UnitState After)>();
            foreach (var unit in affectedCells.SelectMany(cell => queries.Occupants.GetValueOrDefault(cell) ?? []))
            {
                RuleMetrics.Count("execution.morale.visitedUnits");
                RuleMetrics.Count("ai.roundJob.moraleVisitedUnits");
                int local = WorldUnitLayers.Air(state, unit) ? 0 : WorldTurns.LocalPenalty(state, map, unit.Cell, unit.Owner, neutralCamps, occupied);
                int effective = CommandOrders.LocalPenalty(state, unit, local);
                int morale = TurnEconomy.Morale(unit.Morale.Baseline, unit.Morale.Duration, effective, factions[unit.Owner].Shortage,
                    unit.Support.Logistics || unit.Combatant.FoodExempt || unit.Combatant.Has(Ew4Combat.Skill(22)), unit.Combatant.Has(Ew4Combat.Skill(3)));
                if (unit.OrderMorale.Count > 0) morale = CommandOrders.RefreshOrderMorale(state, unit with { LocalPenalty = local }).Morale.Effective;
                if (unit.LocalPenalty != local || unit.Morale.Effective != morale || unit.Combatant.Morale != morale)
                    changes.Add((unit, unit with { LocalPenalty = local, Morale = unit.Morale with { Effective = morale }, Combatant = unit.Combatant with { Morale = morale } }));
            }
            return changes.Count == 0 ? state : PlanningScope.WithLocalMoraleChanges(state, changes);
        }
        var occupants = WorldUnitLayers.Surface(state).ToLookup(u => u.Cell, u => u.Owner);
        List<(UnitState Before, UnitState After)>? updates = null;
        for (int slot = 0; slot < state.Units.Count; slot++)
        {
            var unit = state.Units[slot];
            if (affectedCells != null && !affectedCells.Contains(unit.Cell)) continue;
            RuleMetrics.Count("execution.morale.visitedUnits");
            int local = WorldUnitLayers.Air(state, unit) ? 0 : WorldTurns.LocalPenalty(state, map, unit.Cell, unit.Owner, neutralCamps, occupants);
            int effectiveLocal = CommandOrders.LocalPenalty(state, unit, local);
            int morale = TurnEconomy.Morale(unit.Morale.Baseline, unit.Morale.Duration, effectiveLocal, factions[unit.Owner].Shortage,
                unit.Support.Logistics || unit.Combatant.FoodExempt || unit.Combatant.Has(Ew4Combat.Skill(22)), unit.Combatant.Has(Ew4Combat.Skill(3)));
            if (unit.OrderMorale.Count > 0) morale = CommandOrders.RefreshOrderMorale(state, unit with { LocalPenalty = local }).Morale.Effective;
            if (unit.LocalPenalty == local && unit.Morale.Effective == morale && unit.Combatant.Morale == morale) continue;
            updates ??= new();
            updates.Add((unit, unit with { LocalPenalty = local, Morale = unit.Morale with { Effective = morale }, Combatant = unit.Combatant with { Morale = morale } }));
        }
        return updates == null ? state : PlanningScope.WithLocalMoraleChanges(state, updates);
    }
}
