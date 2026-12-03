using System.Diagnostics;
using Ew4.Core;

internal static class SelectionPerformanceChecks
{
    public static object Run()
    {
        int checks = 0;
        void Check(bool value, string label) { checks++; if (!value) throw new Exception(label); }
        var offers = Enumerable.Range(0, 96).Select(i => new RecruitmentOffer { Id = "offer." + i,
            Building = i % 3 == 0 ? BuildingRequirement.Any : BuildingRequirement.Required,
            MinimumBuildingLevel = i % 4, Cost = new(i, 0, 0), PerTurnLimit = i % 2 == 0 ? 1 : null }).ToArray();
        var basis = WorldChecks.Example();
        basis = basis with { Factions = basis.Factions.Select(f => f with {
            Recruitment = offers.ToDictionary(o => o.Id, _ => new RecruitmentGrant()),
            TurnUses = new Dictionary<string, int> { ["recruitment"] = 1 }
        }).ToArray() };
        foreach (var site in new CellState[] { new(), new() { BuildingKind = "city", BuildingLevel = 2 },
            new() { BuildingKind = "city", BuildingLevel = 3, BuildingConstructionTurns = 1 } })
        {
            var world = basis with { Cells = basis.Cells.Select((c, i) => i == 7 ? site with { Owner = "winner" } : c).ToArray() };
            foreach (int cell in Enumerable.Range(-1, 11))
            {
                var expected = offers.Where(o => WorldActions.CanRecruit(world, cell, o)).ToArray();
                var actual = WorldActions.AvailableRecruitment(world, cell, offers);
                Check(expected.SequenceEqual(actual), "batch preserves eligibility and ordering");
            }
        }
        // A new query must reject invalid input even after the same object was
        // queried successfully; world collections are not permanently trusted.
        var mutable = basis.Cells.ToArray(); var changed = basis with { Cells = mutable };
        WorldActions.AvailableRecruitment(changed, 7, offers);
        mutable[7] = mutable[7] with { Owner = "missing" };
        try { WorldActions.AvailableRecruitment(changed, 7, offers); throw new Exception("invalid world accepted"); }
        catch (RuleViolation) { checks++; }
        try { WorldActions.AvailableRecruitment(basis, 7, [offers[0] with { Cost = new(-1, 0, 0) }]); throw new Exception("invalid offer accepted"); }
        catch (RuleViolation) { checks++; }
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < 30; i++) _ = offers.Where(o => WorldActions.CanRecruit(basis, 7, o)).ToArray();
        double before = clock.Elapsed.TotalMilliseconds; clock.Restart();
        for (int i = 0; i < 30; i++) _ = WorldActions.AvailableRecruitment(basis, 7, offers);
        return new { checks, errors = 0, offers = offers.Length, worldValidationsBefore = offers.Length,
            worldValidationsAfter = 1, beforeMs = before, afterMs = clock.Elapsed.TotalMilliseconds,
            scope = "desktop fixture; not phone latency" };
    }
}
