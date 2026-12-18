using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Ew4.Core;

public sealed record JurisdictionBorder(int First, int Second);
public sealed record TerritorialJurisdictions
{
    private sealed record Structure(int Version, int[] Assignments, JurisdictionBorder[] Borders, int[] Detached, int[] Centers)
    {
        internal bool Matches(TerritorialJurisdictions value) => Version == value.CenterCaptureVersion
            && Assignments.SequenceEqual(value.CellCenters) && Borders.SequenceEqual(value.Borders)
            && Detached.SequenceEqual(value.DetachedCells);
    }
    private sealed class Certificate { internal Structure? Value; }
    private static readonly ConditionalWeakTable<TerritorialJurisdictions, Certificate> certificates = new();
    public int CenterCaptureVersion { get; init; }
    public IReadOnlyList<int> CellCenters { get; init; } = Array.Empty<int>();
    public IReadOnlyList<JurisdictionBorder> Borders { get; init; } = Array.Empty<JurisdictionBorder>();
    public IReadOnlyList<int> DetachedCells { get; init; } = Array.Empty<int>();

    public static bool IsCenter(CellState cell) => cell.BuildingKind is "city" or "industry" or "stable";
    private static bool Land(CellState cell) => cell.Terrain.CanTraverse() && !cell.Terrain.Sea && cell.BuildingKind != "port";

    private static long CenterWeight(CellState cell) => cell.BuildingKind == "city"
        ? 16L + Math.Max(1, cell.BuildingLevel) : 12;

    private static int CompareCenters(WorldState state, int first, int firstDistance, int second, int secondDistance)
    {
        long firstWeight = CenterWeight(state.Cells[first]), secondWeight = CenterWeight(state.Cells[second]);
        int score = (firstDistance * secondWeight).CompareTo(secondDistance * firstWeight);
        if (score != 0) return score;
        int weight = secondWeight.CompareTo(firstWeight);
        return weight != 0 ? weight : first.CompareTo(second);
    }

    // Partition each country's connected land before play. Sea never joins districts.
    public static TerritorialJurisdictions Create(WorldState state)
    {
        var map = new HexMap(state.Width, state.Height);
        var centers = Enumerable.Repeat(-1, state.Cells.Count).ToArray();
        var distances = new int[centers.Length];
        var visited = new int[centers.Length];
        var queue = new Queue<int>();
        var roots = Enumerable.Range(0, centers.Length)
            .Where(i => Land(state.Cells[i]) && IsCenter(state.Cells[i]) && state.Cells[i].Owner != null).ToArray();
        // Faster centers go first. A slower wave cannot regain ground beyond a lost cell.
        foreach (int center in roots.OrderByDescending(c => CenterWeight(state.Cells[c])).ThenBy(c => c))
        {
            centers[center] = center; distances[center] = 0;
            visited[center] = center + 1; queue.Enqueue(center);
            while (queue.Count > 0)
            {
                int cell = queue.Dequeue();
                for (int d = 0; d < 6; d++)
                {
                    int next = map.Neighbor(cell, d);
                    if (next < 0 || visited[next] == center + 1 || !Land(state.Cells[next])
                        || state.Cells[next].Owner != state.Cells[center].Owner) continue;
                    visited[next] = center + 1;
                    int distance = distances[cell] + 1;
                    if (centers[next] >= 0 && CompareCenters(state, center, distance, centers[next], distances[next]) >= 0) continue;
                    centers[next] = center; distances[next] = distance; queue.Enqueue(next);
                }
            }
        }
        ConnectDistricts(state, map, centers, roots);
        // Islands/enclaves still have an administrative label, without creating a sea frontier.
        var detached = new HashSet<int>();
        for (int i = 0; i < centers.Length; i++)
        {
            if (!Land(state.Cells[i]) || centers[i] >= 0 || roots.Length == 0) continue;
            var landDistances = Enumerable.Repeat(-1, centers.Length).ToArray();
            landDistances[i] = 0; queue.Enqueue(i);
            while (queue.Count > 0)
            {
                int cell = queue.Dequeue();
                for (int d = 0; d < 6; d++)
                {
                    int next = map.Neighbor(cell, d);
                    if (next < 0 || !Land(state.Cells[next]) || landDistances[next] >= 0) continue;
                    landDistances[next] = landDistances[cell] + 1; queue.Enqueue(next);
                }
            }
            int nearest = roots.OrderBy(c => state.Cells[c].Owner == state.Cells[i].Owner ? 0 : 1)
                .ThenBy(c => landDistances[c] >= 0 ? 0 : 1)
                .ThenBy(c => (Center: c, Distance: landDistances[c] >= 0 ? landDistances[c] : map.Distance(i, c)),
                    Comparer<(int Center, int Distance)>.Create((a, b) => CompareCenters(state, a.Center, a.Distance, b.Center, b.Distance))).First();
            centers[i] = nearest;
            detached.Add(i);
        }
        var borders = new HashSet<(int, int)>();
        for (int i = 0; i < centers.Length; i++)
        {
            if (centers[i] < 0 || !Land(state.Cells[i]) || detached.Contains(i)) continue;
            for (int d = 0; d < 6; d++)
            {
                int next = map.Neighbor(i, d);
                if (next < 0 || !Land(state.Cells[next]) || centers[next] < 0 || centers[next] == centers[i] || detached.Contains(next)) continue;
                borders.Add((Math.Min(centers[i], centers[next]), Math.Max(centers[i], centers[next])));
            }
        }
        return new() { CenterCaptureVersion = 2, CellCenters = centers, DetachedCells = detached.OrderBy(c => c).ToArray(), Borders = borders.OrderBy(b => b.Item1).ThenBy(b => b.Item2)
            .Select(b => new JurisdictionBorder(b.Item1, b.Item2)).ToArray() };
    }

    private static void ConnectDistricts(WorldState state, HexMap map, int[] centers, int[] roots)
    {
        var connected = new bool[centers.Length];
        var distances = new int[centers.Length];
        var queue = new Queue<int>();
        foreach (int root in roots) { connected[root] = true; queue.Enqueue(root); }
        while (queue.Count > 0)
        {
            int cell = queue.Dequeue();
            for (int d = 0; d < 6; d++)
            {
                int next = map.Neighbor(cell, d);
                if (next < 0 || connected[next] || centers[next] != centers[cell]
                    || state.Cells[next].Owner != state.Cells[cell].Owner) continue;
                connected[next] = true; distances[next] = distances[cell] + 1; queue.Enqueue(next);
            }
        }
        // Multiplicative weights can leave a fast city's land beyond a smaller district.
        // Refill only those fragments, growing from borders already connected to a center.
        var orphaned = new bool[centers.Length];
        for (int i = 0; i < centers.Length; i++)
            if (centers[i] >= 0 && !connected[i]) { orphaned[i] = true; centers[i] = -1; }
        var frontier = new SortedSet<(int Distance, long NegativeWeight, int Center, int Cell)>();
        for (int i = 0; i < centers.Length; i++)
        {
            if (!orphaned[i]) continue;
            for (int d = 0; d < 6; d++)
            {
                int next = map.Neighbor(i, d);
                if (next >= 0 && connected[next] && state.Cells[next].Owner == state.Cells[i].Owner)
                    frontier.Add((distances[next] + 1, -CenterWeight(state.Cells[centers[next]]), centers[next], i));
            }
        }
        while (frontier.Count > 0)
        {
            var entry = frontier.Min; frontier.Remove(entry);
            if (centers[entry.Cell] >= 0) continue;
            centers[entry.Cell] = entry.Center;
            for (int d = 0; d < 6; d++)
            {
                int next = map.Neighbor(entry.Cell, d);
                if (next >= 0 && orphaned[next] && centers[next] < 0 && state.Cells[next].Owner == state.Cells[entry.Cell].Owner)
                    frontier.Add((entry.Distance + 1, entry.NegativeWeight, entry.Center, next));
            }
        }
    }

    public static TerritorialJurisdictions FromAssignments(WorldState state, IReadOnlyList<int> assignments)
    {
        if (assignments.Count != state.Cells.Count) throw new RuleViolation("territory.jurisdictions", "手工辖区格子数量与地图不符");
        var centers = assignments.ToArray();
        for (int i = 0; i < centers.Length; i++)
        {
            int center = centers[i];
            if (center < -1 || center >= centers.Length || !Land(state.Cells[i]) && center != -1
                || Land(state.Cells[i]) && IsCenter(state.Cells[i]) && center != i
                || center >= 0 && (!Land(state.Cells[center]) || !IsCenter(state.Cells[center]) || centers[center] != center))
                throw new RuleViolation("territory.jurisdiction_cell", $"地块{i}的手工辖区中心无效: {center}；中心须为有效城市/工厂/马厩并指向自身，海格/港口/区域外须为-1");
        }
        // Administrative islands may share a label, but must not create a sea frontier.
        var map = new HexMap(state.Width, state.Height);
        var components = Enumerable.Repeat(-1, centers.Length).ToArray();
        var queue = new Queue<int>();
        for (int i = 0; i < centers.Length; i++)
        {
            if (!Land(state.Cells[i]) || components[i] >= 0) continue;
            components[i] = i;queue.Enqueue(i);
            while (queue.Count > 0)
            {
                int cell = queue.Dequeue();
                for (int d = 0; d < 6; d++)
                {
                    int next = map.Neighbor(cell, d);
                    if (next < 0 || !Land(state.Cells[next]) || components[next] >= 0) continue;
                    components[next] = i;queue.Enqueue(next);
                }
            }
        }
        var detached = Enumerable.Range(0, centers.Length).Where(i => centers[i] >= 0 && components[i] != components[centers[i]]).ToHashSet();
        var borders = new HashSet<(int, int)>();
        for (int i = 0; i < centers.Length; i++)
        {
            if (centers[i] < 0 || detached.Contains(i)) continue;
            for (int d = 0; d < 6; d++)
            {
                int next = map.Neighbor(i, d);
                if (next < 0 || centers[next] < 0 || centers[next] == centers[i] || detached.Contains(next)) continue;
                borders.Add((Math.Min(centers[i], centers[next]), Math.Max(centers[i], centers[next])));
            }
        }
        var result = new TerritorialJurisdictions { CenterCaptureVersion = 2, CellCenters = centers,
            DetachedCells = detached.OrderBy(c => c).ToArray(), Borders = borders.OrderBy(b => b.Item1).ThenBy(b => b.Item2).Select(b => new JurisdictionBorder(b.Item1, b.Item2)).ToArray() };
        result.Validate(state);return result;
    }

    public void Validate(WorldState state)
    {
        certificates.TryGetValue(this, out var certificate);
        var structure = certificate == null ? null : Volatile.Read(ref certificate.Value);
        if (structure != null && structure.Matches(this))
        {
            // Compare every structural value against independently owned arrays.
            // Center buildings and terrain still depend on the candidate world.
            if (CellCenters.Count != state.Cells.Count || structure.Centers.Any(c =>
                !(IsCenter(state.Cells[c]) || CenterCaptureVersion < 2 && state.Cells[c].BuildingKind == "port")
                || !state.Cells[c].Terrain.Active))
                throw new RuleViolation("territory.jurisdictions", "Invalid fixed jurisdiction map or border graph");
            RuleMetrics.Count("world.jurisdictionStructureHits");
            return;
        }
        // The same district center occurs at every hex in its district. Validate
        // each referenced center once per call, not once per member hex. Changed
        // or uncertified inputs still check every entry for bounds and structure.
        var centers = new HashSet<int>();
        if (CenterCaptureVersion is < 0 or > 2 || CellCenters.Count != state.Cells.Count || CellCenters.Any(c => c < -1 || c >= state.Cells.Count
            || c >= 0 && centers.Add(c) && (!(IsCenter(state.Cells[c]) || CenterCaptureVersion < 2 && state.Cells[c].BuildingKind == "port") || !state.Cells[c].Terrain.Active || CellCenters[c] != c))
            || Borders.Any(b => b.First < 0 || b.Second <= b.First || b.Second >= state.Cells.Count
                || CellCenters[b.First] != b.First || CellCenters[b.Second] != b.Second)
            || Borders.Distinct().Count() != Borders.Count || DetachedCells.Any(c => c < 0 || c >= state.Cells.Count)
            || DetachedCells.Distinct().Count() != DetachedCells.Count)
            throw new RuleViolation("territory.jurisdictions", "Invalid fixed jurisdiction map or border graph");
        if (certificate != null) Volatile.Write(ref certificate.Value, new Structure(CenterCaptureVersion,
            CellCenters.ToArray(), Borders.ToArray(), DetachedCells.ToArray(), centers.ToArray()));
    }
    public TerritorialJurisdictions Copy()
    {
        var copy = this with { CellCenters = CellCenters.ToArray(), Borders = Borders.ToArray(), DetachedCells = DetachedCells.ToArray() };
        certificates.TryGetValue(this, out var source);
        certificates.Add(copy, new() { Value = source == null ? null : Volatile.Read(ref source.Value) });
        return copy;
    }
}

public static class JurisdictionClaims
{
    public static bool CanBuildFort(WorldState state, int cell, string owner) => state.Jurisdictions == null
        || state.Jurisdictions.CellCenters[cell] is int center && center >= 0 && state.Cells[center].Owner == owner;

    private static bool SameDistrict(WorldState state, int first, int second) => state.Jurisdictions!.CellCenters[first] >= 0
        && state.Jurisdictions.CellCenters[first] == state.Jurisdictions.CellCenters[second];

    private static bool AlliedTerritory(WorldState state, int cell, string owner) => state.Cells[cell].Owner is string previous
        && previous != owner && WorldDiplomacy.Allied(state, previous, owner);

    private static bool Human(WorldState state, string owner) => PlanningScope.Queries(state)?.Factions.TryGetValue(owner, out var faction) == true
        ? faction.Human : state.Factions.Any(f => f.Id == owner && f.Human);

    private static bool ProtectedPlayerTerritory(WorldState state, int cell, string owner) =>
        AlliedTerritory(state, cell, owner) && !Human(state, owner) && Human(state, state.Cells[cell].Owner!);

    private static bool CanOccupyAlliedSite(WorldState state, int cell, string owner) =>
        !ProtectedPlayerTerritory(state, cell, owner)
        && (TerritorialJurisdictions.IsCenter(state.Cells[cell]) || state.Cells[cell].BuildingKind == "port");

    private static IReadOnlyList<CellState> PreserveAllies(WorldState state, IReadOnlyList<CellState> proposed, string owner, HashSet<int>? occupied = null) =>
        proposed.Select((c, i) => c.Owner != state.Cells[i].Owner && AlliedTerritory(state, i, owner)
            && !(occupied?.Contains(i) == true && CanOccupyAlliedSite(state, i, owner)) ? state.Cells[i] : c).ToArray();

    private sealed class Policy
    {
        private readonly WorldState state;
        private readonly string owner;
        private readonly HexMap map;
        private HashSet<int>? allowed;
        private readonly Dictionary<int, UnitState[]> occupants;
        private readonly PlanningQueries? queries;
        private JurisdictionQueries? districts;
        private JurisdictionQueries Districts => districts ??= queries?.Jurisdictions ?? new(state);
        private HashSet<int> Allowed => allowed ??= new(Districts.Allowed(owner));
        private readonly bool transferAllies;
        internal readonly HashSet<int> Released = new();
        internal Policy(WorldState state, string owner, bool transferAllies = false)
        {
            this.state = state; this.owner = owner; this.transferAllies = transferAllies; map = new(state.Width, state.Height);
            queries = PlanningScope.Queries(state);
            occupants = queries?.Occupants ?? state.Units.GroupBy(u => u.Cell).ToDictionary(g => g.Key, g => g.ToArray());
        }
        internal IEnumerable<int> Ring(int center)
        {
            yield return center;
            for (int d = 0; d < 6; d++) { int n = map.Neighbor(center, d); if (n >= 0) yield return n; }
        }
        internal void OccupiedCenter(int center) => Allowed.Add(center);
        internal IReadOnlyList<int> DistrictCells(int center) => Districts.Cells(center);
        internal bool CanClaim(int cell, bool occupyFarm = false, bool occupiedSite = false, bool requireFrontier = false)
        {
            var site = state.Cells[cell];
            if (ProtectedPlayerTerritory(state, cell, owner)) return false;
            if ((!transferAllies && AlliedTerritory(state, cell, owner)) || !site.Terrain.CanTraverse()) return false;
            // A district follows the faction actually occupying its center.
            // Allied paint, facilities and allied garrisons must not leave holes
            // in that transfer. This changes land ownership, never army owners.
            if (transferAllies && AlliedTerritory(state, cell, owner) && !site.Terrain.Sea
                && (!occupants.TryGetValue(cell, out var alliedGarrison)
                    || alliedGarrison.All(u => WorldDiplomacy.Allied(state, owner, u.Owner)))) return true;
            // Passive claims cannot take a garrison's ground; a destroyed fort has been released.
            if (!occupiedSite && !Released.Contains(cell) && occupants.TryGetValue(cell, out var garrison) && garrison.Any(u => u.Owner != owner)) return false;
            // Facilities only change hands through an actual occupation, never a neighboring ring.
            if (site.BuildingKind != null && !occupiedSite) return false;
            if (occupiedSite && (TerritorialJurisdictions.IsCenter(site) || site.BuildingKind == "port")) return true;
            if (site.Terrain.Sea
                || requireFrontier && (Districts.Detached.Contains(cell) || !Allowed.Contains(state.Jurisdictions!.CellCenters[cell]))) return false;
            foreach (int guard in Ring(cell))
            {
                if (Released.Contains(guard)) continue;
                if (!occupyFarm && state.Cells[guard].BuildingKind == "farmland" && state.Cells[guard].Owner is string farmer && farmer != owner) return false;
                if (SameDistrict(state, cell, guard) && occupants.TryGetValue(guard, out var guards)
                    && guards.Any(u => u.Combatant.Profile.Category == "fort" && u.Owner != owner)) return false;
            }
            return true;
        }
    }

    public static IReadOnlyList<CellState> Filter(WorldState state, IReadOnlyList<CellState> proposed, string owner, bool requireFrontier = false)
    {
        if (state.Cells is FrozenWorldCells source && proposed is FrozenWorldCells frozen
            && frozen.TryChangesFrom(source, out var changed)
            && changed.All(i => proposed[i] == (state.Cells[i] with { Owner = proposed[i].Owner })))
        {
            var result = new OwnershipBuffer(proposed);
            var changedPolicy = state.Jurisdictions == null ? null : new Policy(state, owner);
            foreach (int i in changed)
                if (AlliedTerritory(state, i, owner) || !(proposed[i].Owner == null && proposed[i].Terrain.Sea
                    && state.Cells[i].BuildingKind == null) && changedPolicy != null && !changedPolicy.CanClaim(i, requireFrontier: requireFrontier))
                    result.SetOwner(i, state.Cells[i].Owner);
            RuleMetrics.Count("territory.filter.changedCells", changed.Count);
            return result.Seal();
        }
        proposed = PreserveAllies(state, proposed, owner);
        if (state.Jurisdictions == null) return proposed;
        var policy = new Policy(state, owner);
        return proposed.Select((c, i) => c.Owner == state.Cells[i].Owner || c.Owner == null && c.Terrain.Sea && state.Cells[i].BuildingKind == null
            || policy.CanClaim(i, requireFrontier: requireFrontier) ? c : state.Cells[i]).ToArray();
    }

    public static IReadOnlyList<CellState> Move(WorldState state, IReadOnlyList<CellState> proposed, IReadOnlyList<int> path, string owner)
    {
        var occupied = path.Skip(1).ToHashSet();
        proposed = PreserveAllies(state, proposed, owner, occupied);
        if (state.Jurisdictions == null) return proposed;
        var policy = new Policy(state, owner);
        var capturedFarms = new List<int>();
        foreach (int cell in path.Skip(1).Distinct())
        {
            if (state.Cells[cell].BuildingKind != "farmland" || state.Cells[cell].Owner == owner || proposed[cell].Owner != owner) continue;
            policy.Released.Add(cell);
            if (policy.CanClaim(cell, true, true, requireFrontier: false)) capturedFarms.Add(cell); else policy.Released.Remove(cell);
        }
        var result = proposed.Select((c, i) => c.Owner == state.Cells[i].Owner || c.Owner == null && c.Terrain.Sea && state.Cells[i].BuildingKind == null
            || occupied.Contains(i) && CanOccupyAlliedSite(state, i, owner) && AlliedTerritory(state, i, owner)
            || policy.CanClaim(i, capturedFarms.Contains(i), occupied.Contains(i)) ? c : state.Cells[i]).ToArray();
        foreach (int farm in capturedFarms)
            foreach (int cell in policy.Ring(farm))
                if (cell == farm || policy.CanClaim(cell, requireFrontier: true)) result[cell] = result[cell] with { Owner = owner };
        foreach (int center in path.Skip(1).Distinct().Where(i => TerritorialJurisdictions.IsCenter(state.Cells[i])
            && (state.Cells[i].Owner != owner || Human(state, owner)) && result[i].Owner == owner))
            TransferDistrict(state, result, center, owner, new Policy(state, owner, true), alliedOnly: state.Cells[center].Owner == owner);
        return result;
    }

    internal static void MoveOwners(WorldState state, OwnershipBuffer result, IReadOnlyList<int> path, string owner)
    {
        var occupied = path.Skip(1).ToHashSet();
        foreach (int i in result.Touched.ToArray())
            if (result[i].Owner != state.Cells[i].Owner && AlliedTerritory(state, i, owner)
                && !(occupied.Contains(i) && CanOccupyAlliedSite(state, i, owner)))
                result.SetOwner(i, state.Cells[i].Owner);
        if (state.Jurisdictions == null) return;
        var policy = new Policy(state, owner);
        var capturedFarms = new HashSet<int>();
        foreach (int cell in path.Skip(1).Distinct())
        {
            if (state.Cells[cell].BuildingKind != "farmland" || state.Cells[cell].Owner == owner || result[cell].Owner != owner) continue;
            policy.Released.Add(cell);
            if (policy.CanClaim(cell, true, true)) capturedFarms.Add(cell); else policy.Released.Remove(cell);
        }
        foreach (int i in result.Touched.ToArray())
        {
            var c = result[i];
            if (c.Owner == state.Cells[i].Owner || c.Owner == null && c.Terrain.Sea && state.Cells[i].BuildingKind == null
                || occupied.Contains(i) && CanOccupyAlliedSite(state, i, owner) && AlliedTerritory(state, i, owner)
                || policy.CanClaim(i, capturedFarms.Contains(i), occupied.Contains(i))) continue;
            result.SetOwner(i, state.Cells[i].Owner);
        }
        foreach (int farm in path.Skip(1).Distinct().Where(capturedFarms.Contains))
            foreach (int cell in policy.Ring(farm))
                if (cell == farm || policy.CanClaim(cell, requireFrontier: true)) result.SetOwner(cell, owner);
        foreach (int center in path.Skip(1).Distinct().Where(i => TerritorialJurisdictions.IsCenter(state.Cells[i])
            && (state.Cells[i].Owner != owner || Human(state, owner)) && result[i].Owner == owner))
        {
            var transfer = new Policy(state, owner, true);
            transfer.OccupiedCenter(center);
            foreach (int i in transfer.DistrictCells(center))
                if ((state.Cells[center].Owner != owner || AlliedTerritory(state, i, owner)) && transfer.CanClaim(i, true)) result.SetOwner(i, owner);
        }
    }

    private static void TransferDistrict(WorldState state, CellState[] result, int center, string owner, Policy policy, bool alliedOnly = false)
    {
        policy.OccupiedCenter(center);
        foreach (int i in policy.DistrictCells(center))
            if ((!alliedOnly || AlliedTerritory(state, i, owner)) && policy.CanClaim(i, true)) result[i] = result[i] with { Owner = owner };
    }

    public static WorldState UpgradeCapturedDistricts(WorldState state, WorldState original)
    {
        if (state.Jurisdictions == null || state.Jurisdictions.CenterCaptureVersion >= 2) return state;
        state = state with { Jurisdictions = original.Jurisdictions! with { CenterCaptureVersion = 0 } };
        var result = state.Cells.ToArray();
        for (int center = 0; center < result.Length; center++)
        {
            string? owner = state.Cells[center].Owner;
            if (!TerritorialJurisdictions.IsCenter(state.Cells[center]) || owner == null || owner == original.Cells[center].Owner) continue;
            // Reconstruct the frontier before this old-save capture, without granting a deep/sea shortcut.
            var before = state with { Cells = state.Cells.Select((c, i) => i == center ? c with { Owner = original.Cells[i].Owner } : c).ToArray() };
            var policy = new Policy(before, owner, true);
            if (AlliedTerritory(before, center, owner) || policy.CanClaim(center, occupiedSite: true)) TransferDistrict(before, result, center, owner, policy);
        }
        return state with { Cells = result, Jurisdictions = state.Jurisdictions with { CenterCaptureVersion = 2 } };
    }

    public static IReadOnlyList<CellState> DestroyFort(WorldState before, int cell, string owner)
    {
        if (before.Jurisdictions == null) return before.Cells;
        int center = before.Jurisdictions.CellCenters[cell];
        if (!Human(before, owner) && center >= 0 && before.Cells[center].Owner is string controller
            && Human(before, controller) && WorldDiplomacy.Allied(before, owner, controller)) owner = controller;
        var policy = new Policy(before, owner); policy.Released.Add(cell);
        // Destroying a deep or overseas fort cannot bypass the city frontier.
        if (!policy.CanClaim(cell, true, requireFrontier: true)) return before.Cells;
        var result = before.Cells.ToArray();
        foreach (int target in policy.Ring(cell))
            if (SameDistrict(before, cell, target) && policy.CanClaim(target, true, requireFrontier: true)) result[target] = result[target] with { Owner = owner };
        return result;
    }
}
