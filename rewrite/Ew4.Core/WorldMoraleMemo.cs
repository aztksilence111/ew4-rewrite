using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

internal sealed class WorldMoraleMemo
{
    private WorldState? previous;
    private string[]? neutral;
    internal void Clear() { previous = null; neutral = null; }
    internal WorldState Refresh(WorldState state, IReadOnlyCollection<string> neutralCamps)
    {
        var old = previous;
        HashSet<int>? affected = null;
        bool supported = PlanningScope.FrozenSnapshots && PlanningScope.Queries(state) != null && state.Cells is FrozenWorldCells;
        if (supported && old != null && neutral != null && neutral.SequenceEqual(neutralCamps)
            && CopiedConfigurationIdentity.Same(old.UnitLayers, state.UnitLayers)
            && CopiedConfigurationIdentity.Same(old.DiplomaticRelations, state.DiplomaticRelations)
            && ReferenceEquals(old.NeutralHostilities, state.NeutralHostilities)
            && ReferenceEquals(old.DiplomacyNeutralCamps, state.DiplomacyNeutralCamps)
            && old.Width == state.Width && old.Height == state.Height && old.Factions.Count == state.Factions.Count
            && old.Factions.Zip(state.Factions, (first, second) => first.Id == second.Id
                && first.Camp == second.Camp && first.Shortage == second.Shortage).All(same => same))
        {
            affected = new();
            var map = new HexMap(state.Width, state.Height);
            void Near(int cell) { foreach (int site in map.Within(cell, 1, true)) affected.Add(site); }
            var facts = WorldExecutionContext.Compare(old, state);
            foreach (int cell in facts.Cells) Near(cell);
            if (facts.SameMembershipChanges is { } changes)
                foreach (var pair in changes) { Near(pair.Before.Cell); Near(pair.After.Cell); }
            else
            {
                foreach (var id in facts.RemovedUnits) Near(facts.OldUnits[id].Cell);
                foreach (var id in facts.AddedUnits) Near(facts.NewUnits[id].Cell);
                foreach (var id in facts.UpdatedUnits)
                {
                    if (facts.OldUnits.TryGetValue(id, out var unit)) Near(unit.Cell);
                    Near(facts.NewUnits[id].Cell);
                }
            }
            // Grant sources can die remotely, owner epochs advance, and a
            // one-action shield expires with revision. Revisit these recipients.
            if (state.Units is FrozenWorldUnits)
            {
                foreach (string kind in new[] { "orders", "morale", "penalty" })
                    foreach (var unit in FrozenWorldUnits.Grants(state.Units, kind)) affected.Add(unit.Cell);
            }
            else
                foreach (var unit in state.Units)
                    if (unit.Orders.Count > 0 || unit.OrderMorale.Count > 0 || unit.LocalPenalty > 0) affected.Add(unit.Cell);
            RuleMetrics.Count("execution.morale.localRefreshes");
        }
        else RuleMetrics.Count("execution.morale.fullRefreshes");
        var next = WorldDeaths.RefreshMorale(state, neutralCamps, affected);
        if (supported)
        {
            // Own an array produced by a death/global refresh before retaining
            // it across actions. Never give a caller-owned wrapper a certificate.
            var owned = next.Units is FrozenWorldUnits or DetachedUnitSnapshot ? next.Units : FrozenWorldUnits.Copy(next.Units);
            if (!ReferenceEquals(owned, next.Units))
            {
                var beforeCopy = next;
                next = next with { Units = owned };
                RoundPlanningContext.Current?.Writes.Alias(beforeCopy, next);
            }
            previous = next;
            if (neutral == null || !neutral.SequenceEqual(neutralCamps)) neutral = neutralCamps.ToArray();
        }
        else Clear();
        return next;
    }
}
