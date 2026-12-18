using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

// Geometry/terrain only. Occupancy, diplomacy, the actor's range grants and
// self-exclusion remain live checks at each request.
internal sealed class AssignedGoalTerrainCache
{
    private sealed record Key(object Terrain, int Width, int Height, int Goal, int Radius,
        bool Occupied, bool Air, bool Naval, bool Transport);
    private readonly Dictionary<Key, int[]> entries = new();
    private readonly Queue<Key> order = new();
    internal int[] Get(WorldState world, UnitState unit, int goal, int radius,
        bool occupied, bool transport, string navalCategory)
    {
        bool air = WorldUnitLayers.Air(world, unit), naval = unit.Combatant.Profile.Category == navalCategory;
        Key? key = world.Cells is FrozenWorldCells cells
            ? new(cells.TerrainIdentity, world.Width, world.Height, goal, radius, occupied, air, naval, transport) : null;
        if (key != null && entries.TryGetValue(key, out var cached))
        { RuleMetrics.Count("ai.layers.goalTerrainReuse"); return cached; }
        var map = new HexMap(world.Width, world.Height);
        var result = (occupied ? map.Within(goal, radius, true) : new[] { goal })
            .Where(cell => WorldUnitLayers.ValidTerrain(world, unit.Combatant.Profile, cell)
                && (air || world.Cells[cell].Terrain.Sea == naval || transport && world.Cells[cell].Terrain.Sea)).ToArray();
        if (key != null)
        {
            if (entries.Count == 256) entries.Remove(order.Dequeue());
            entries.Add(key, result); order.Enqueue(key);
        }
        RuleMetrics.Count("ai.layers.goalTerrainPrepared");
        return result;
    }
}
