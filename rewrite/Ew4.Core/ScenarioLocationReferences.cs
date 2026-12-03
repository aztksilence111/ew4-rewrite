using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Ew4.Core;

// A location-only proof for an engine-owned event shell and engine-owned cells.
// It says nothing about faction membership, history, templates or a whole world.
internal sealed class ScenarioLocationReferences
{
    private readonly int[] traversable, activeOrTraversable, buildings;
    private readonly ConditionalWeakTable<FrozenWorldCells, Proof> proofs = new();
    private sealed class Proof { internal int Modes; }

    internal ScenarioLocationReferences(IEnumerable<ScriptedScenarioEvent> events)
    {
        var land = new HashSet<int>(); var layered = new HashSet<int>(); var sites = new HashSet<int>();
        foreach (var ev in events)
        {
            foreach (var c in ScenarioRules.Conditions(ev))
                foreach (int cell in c.Cells) (c.Type == "unit_at" ? layered : land).Add(cell);
            foreach (var e in ScenarioRules.Effects(ev))
            {
                // Template profiles and layer policies can change independently.
                // Their terrain checks continue on every use in ScenarioRules.
                if (e.Type != "unit_spawn" || e.UnitTemplate == null)
                    foreach (int cell in e.Cells) land.Add(cell);
                if (e.Type is "faction_homeland" or "faction_core" or "core_add" or "core_remove" or "faction_capital")
                    foreach (int cell in e.Cells) sites.Add(cell);
                if (e.Capital is int capital) sites.Add(capital);
            }
        }
        traversable = land.ToArray(); activeOrTraversable = layered.ToArray(); buildings = sites.ToArray();
    }

    internal bool Valid(WorldState world)
    {
        if (world.Cells is not FrozenWorldCells cells) return false;
        int mode = WorldUnitLayers.Enabled(world) ? 2 : 1;
        var proof = proofs.GetValue(cells, _ => new());
        if ((Volatile.Read(ref proof.Modes) & mode) != 0)
        { RuleMetrics.Count("scenario.locationReferenceReuse"); return true; }
        RuleMetrics.Count("scenario.locationReferenceScans");
        bool Index(int i) => i >= 0 && i < cells.Count;
        if (traversable.Any(i => !Index(i) || !cells[i].Terrain.CanTraverse())
            || activeOrTraversable.Any(i => !Index(i) || (mode == 2 ? !cells[i].Terrain.Active : !cells[i].Terrain.CanTraverse()))
            || buildings.Any(i => !Index(i) || !DemandDiplomacy.Counts(cells[i])))
            return false; // Preserve the original validator's rejection and error order.
        lock (proof) Volatile.Write(ref proof.Modes, proof.Modes | mode);
        return true;
    }
}
