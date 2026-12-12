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
            Units = state.Units.Where(u => u.Id != unitId).ToArray(),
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
            var armyCells = new HashSet<int>(next.Units.Where(u => u.Owner == unit.Owner).Select(u => u.Cell));
            var assets = next.Cells.Select((c, i) => (c, i)).Where(p => p.c.Owner == unit.Owner)
                .Select(p => new SurvivalAsset(armyCells.Contains(p.i), p.c.BuildingKind)).Append(new SurvivalAsset(armyCells.Count > 0, null));
            if (FactionSurvival.Defeated(assets, faction.Survival))
            {
                string? recipient = successor != null && next.Factions.Any(f => f.Id == successor && !f.Defeated) ? successor : null;
                var transfer = WorldEvents.Surrender(next, unit.Owner, recipient);
                next = transfer.State; notices.AddRange(transfer.Notices); defeated = true;
            }
        }
        var site = next.Cells[unit.Cell];
        if (!WorldUnitLayers.Air(state, unit) && site.Terrain.Sea && site.BuildingKind == null && !WorldUnitLayers.Surface(next).Any(u => u.Cell == unit.Cell))
            next = next with { Cells = next.Cells.Select((c, i) => i == unit.Cell ? c with { Owner = null } : c).ToArray() };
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
        var factions = state.Factions.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var occupants = WorldUnitLayers.Surface(state).ToLookup(u => u.Cell, u => u.Owner);
        UnitState[]? units = null;
        for (int slot = 0; slot < state.Units.Count; slot++)
        {
            var unit = state.Units[slot];
            if (affectedCells != null && !affectedCells.Contains(unit.Cell)) continue;
            int local = WorldUnitLayers.Air(state, unit) ? 0 : WorldTurns.LocalPenalty(state, map, unit.Cell, unit.Owner, neutralCamps, occupants);
            int effectiveLocal = CommandOrders.LocalPenalty(state, unit, local);
            int morale = TurnEconomy.Morale(unit.Morale.Baseline, unit.Morale.Duration, effectiveLocal, factions[unit.Owner].Shortage,
                unit.Support.Logistics || unit.Combatant.FoodExempt || unit.Combatant.Has(Ew4Combat.Skill(22)), unit.Combatant.Has(Ew4Combat.Skill(3)));
            if (unit.OrderMorale.Count > 0) morale = CommandOrders.RefreshOrderMorale(state, unit with { LocalPenalty = local }).Morale.Effective;
            if (unit.LocalPenalty == local && unit.Morale.Effective == morale && unit.Combatant.Morale == morale) continue;
            units ??= state.Units.ToArray();
            units[slot] = unit with { LocalPenalty = local, Morale = unit.Morale with { Effective = morale }, Combatant = unit.Combatant with { Morale = morale } };
        }
        return units == null ? state : state with { Units = units };
    }
}
