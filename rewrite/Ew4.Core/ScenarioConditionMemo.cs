using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Ew4.Core;

// One round worker, frozen event definitions only. No script result is cached.
// Keys are owned dependency tokens/values; constructing them never scans a map.
internal sealed class ScenarioConditionMemo
{
    private readonly record struct Stamp(object? Data, object? Factions, string? Active, string? Player);
    private sealed class Identity : IEqualityComparer<ScenarioCondition>
    {
        public bool Equals(ScenarioCondition? x, ScenarioCondition? y) => ReferenceEquals(x, y);
        public int GetHashCode(ScenarioCondition value) => RuntimeHelpers.GetHashCode(value);
    }
    private readonly Dictionary<ScenarioCondition, (Stamp Stamp, bool Value)> values = new(new Identity());
    internal void Clear() => values.Clear();
    internal bool Match(WorldState world, ScenarioCondition condition, Func<bool> evaluate)
    {
        object? data;
        object? factions = null;
        switch (condition.Type)
        {
            case "city_count": case "objective_count": case "territory_count": case "cells_owned":
                if (world.Cells is not FrozenWorldCells cells) return evaluate();
                data = cells.ScenarioSitesIdentity;
                factions = world.Factions; break;
            case "unit_count":
                if (world.Units is not FrozenWorldUnits units) return evaluate();
                data = units.RosterIdentity;
                factions = world.Factions; break;
            default: return evaluate();
        }
        var stamp = new Stamp(data, factions, world.ActiveFaction, world.ScenarioPlayerFaction);
        if (values.TryGetValue(condition, out var cached) && cached.Stamp == stamp)
        {
            RuleMetrics.Count("execution.scenario.conditionReused"); return cached.Value;
        }
        bool result = evaluate(); values[condition] = (stamp, result);
        RuleMetrics.Count("execution.scenario.conditionComputed");
        return result;
    }
}
