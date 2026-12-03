using System.Text.Json;
using Ew4.Core;
using Ew4.Persistence;

internal static class LightweightRuntimeChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool pass, string message) { checks++; if (!pass) throw new InvalidOperationException(message); }
        var world = WorldChecks.Example().Copy();
        var unit = world.Units[0];
        var input = Enumerable.Range(0, 100).Select(i => unit with { Id = "page-" + i }).ToArray();
        var owned = FrozenWorldUnits.Copy(input);
        Check(owned is FrozenWorldUnits, "Unit snapshot did not acquire owned pages");
        Check(ReferenceEquals(owned, FrozenWorldUnits.Copy(owned)), "Owned pages were recopied");
        var replaced = FrozenWorldUnits.Replace(owned, "page-37", owned[37] with { Acted = !owned[37].Acted });
        Check(replaced[37].Acted != owned[37].Acted, "Unit overlay lost the changed value");
        Check(Enumerable.Range(0, 100).Where(i => i != 37).All(i => ReferenceEquals(owned[i], replaced[i])), "Unit overlay copied unchanged records");
        Check(JsonSerializer.Serialize(replaced) == JsonSerializer.Serialize(owned.Select((u, i) => i == 37 ? u with { Acted = !u.Acted } : u)),
            "Persistent unit order or serialization changed");
        input[0] = input[0] with { Cell = 999 };
        Check(owned[0].Cell != 999, "External unit array became engine-owned");

        var participants = new[] { "first" }; var positions = new[] { 1 }; var goals = new[] { 1 };
        var mutable = world with { Units = [unit with { PlayerControl = new(unit.Owner, Goals: goals),
            Orders = [new("skill", "instance", unit.Id, unit.Owner, null, 1, 0, Participants: participants, Positions: positions)] }] };
        var copy = mutable.Copy();
        participants[0] = "changed"; positions[0] = 99; goals[0] = 99;
        Check(copy.Units[0].Orders[0].Participants![0] == "first" && copy.Units[0].Orders[0].Positions![0] == 1
            && copy.Units[0].PlayerControl!.Goals![0] == 1, "Nested order/control arrays leaked through a snapshot");
        Check(FrozenWorldUnits.Copy(mutable.Units) is not FrozenWorldUnits, "Mutable public payload was marked shareable");

        var passive = new ExtensionSkill { Id = "read-only" };
        var ai = new WorldAiRules { Movement = new() { Extensions = new(new Dictionary<string, ExtensionSkill> { [passive.Id] = passive }) } };
        var mutableUnits = world.Units.ToArray(); var queryWorld = world with { Units = mutableUnits };
        using (PlanningScope.Begin(ai, new(), new(), snapshots: true))
        {
            queryWorld.Validate();
            var query = PlanningScope.Queries(queryWorld)!;
            Check(query != null && !PlanningScope.IsValidated(queryWorld), "Read index acquired a whole-world validation proof");
            Check(ReferenceEquals(query, PlanningScope.Queries(queryWorld)), "Read indexes were rebuilt within the same query");
            _ = query!.Units;
            using (PlanningScope.Suspend())
            {
                Check(PlanningScope.Queries(queryWorld) == null, "Unknown callback inherited read indexes");
                mutableUnits[0] = mutableUnits[0] with { RemainingMovement = 0 };
            }
            var refreshed = PlanningScope.Queries(queryWorld)!;
            Check(!ReferenceEquals(query, refreshed) && refreshed.Units[mutableUnits[0].Id].RemainingMovement == 0,
                "Unknown callback retained stale ancestor indexes");
        }
        Check(PlanningScope.Queries(queryWorld) == null, "Read scope leaked after disposal");
        using (PlanningScope.Begin(ai, new(), new(), snapshots: true))
        {
            var snapshot = new WorldActions.MoveCandidateSnapshot(world, ai.Movement);
            using (PlanningScope.BeginOwnedCandidate(snapshot))
            {
                Check(PlanningScope.IsValidated(snapshot.State) && !PlanningScope.IsValidated(world), "Private candidate proof escaped to a public source");
                var invalid = snapshot.State with { Units = snapshot.State.Units.Select((u, i) => i == 0 ? u with { Cell = 999999 } : u).ToArray() };
                bool rejected = false;
                try { invalid.Validate(); } catch (RuleViolation) { rejected = true; }
                Check(rejected, "Arbitrary candidate clone inherited validation");
            }
            Check(!PlanningScope.IsValidated(snapshot.State), "Private candidate proof escaped its operation");
            var embedded = world with { ScenarioEvents = [new() { Id = "embedded", Effects = [new() {
                Type = "commander_assign", CommanderTemplate = new() { Extensions = new(new Dictionary<string, ExtensionSkill>(), new Unknown()) } }] }] };
            Check(!PlanningScope.CanQueryWorld(embedded) && PlanningScope.Queries(embedded) == null, "Embedded unknown template callback acquired query permission");
            using (PlanningScope.BeginIsolatedExecution(embedded, emptyBus(), new(), new(), new(), new()))
            {
                int validations = 0;
                PlanningScope.Validate(embedded, () => validations++); PlanningScope.Validate(embedded, () => validations++);
                Check(validations == 2 && !PlanningScope.IsValidated(embedded), "Embedded unknown adapter acquired request trust");
            }
        }
        var empty = new RuleEventBus(new Dictionary<string, ExtensionSkill>());
        var isolatedWorld = WorldChecks.Example().Copy();
        using (var metrics = RuleMetrics.Begin())
        using (PlanningScope.BeginIsolatedExecution(isolatedWorld, empty, ai, new(), new(), new()))
        {
            isolatedWorld.Validate(); isolatedWorld.Validate();
            Check(metrics.Counts().GetValueOrDefault("world.validate.calls") == 1
                && !PlanningScope.IsValidated(isolatedWorld), "Isolated validation memo granted projection trust or reran full validation");
            (isolatedWorld with { }).Validate();
            Check(metrics.Counts().GetValueOrDefault("world.validate.calls") == 2, "Record equality inherited an exact-object memo");
            var detached = isolatedWorld.Copy();
            var randomOnly = PlanningScope.WithAiRandomState(detached, detached.AiRandomState + 1);
            var revisionOnly = PlanningScope.WithRevision(randomOnly, randomOnly.Revision + 1);
            detached.Validate(); randomOnly.Validate(); revisionOnly.Validate();
            Check(metrics.Counts().GetValueOrDefault("world.validate.calls") == 2
                && !PlanningScope.IsValidated(revisionOnly), "Value-preserving Mod derivatives lost their request proof or acquired candidate trust");
            bool negativeRevisionRejected = false;
            try { PlanningScope.WithRevision(revisionOnly, -1).Validate(); } catch (RuleViolation) { negativeRevisionRejected = true; }
            Check(negativeRevisionRejected, "Invalid revision inherited a request proof");
            using (PlanningScope.Suspend()) ((CellState[])isolatedWorld.Cells)[0] = isolatedWorld.Cells[0] with { Environment = -1 };
            // A copied list can also be mutated by unknown code. Suspension must
            // revoke derivative proofs before the callback, including on failure.
            using (PlanningScope.Suspend()) ((CellState[])detached.Cells)[0] = detached.Cells[0] with { Environment = -1 };
            bool derivativeRejected = false;
            try { detached.Validate(); } catch (RuleViolation) { derivativeRejected = true; }
            Check(derivativeRejected, "Unknown callback retained a derivative request proof");
            bool rejected = false;
            try { isolatedWorld.Validate(); } catch (RuleViolation) { rejected = true; }
            Check(rejected, "Unknown callback retained an ancestor isolated-world memo");
        }
        using (var metrics = RuleMetrics.Begin())
        using (PlanningScope.BeginIsolatedExecution(world, new(new Dictionary<string, ExtensionSkill>(), new Unknown()), ai, new(), new(), new()))
        {
            world.Validate(); world.Validate();
            Check(metrics.Counts().GetValueOrDefault("world.validate.calls") == 2, "Unknown adapter acquired isolated execution reuse");
        }
        Check(!PlanningScope.IsValidated(world), "Isolated execution leaked after request exit");
        return checks;
        static RuleEventBus emptyBus() => new(new Dictionary<string, ExtensionSkill>());
    }
    private sealed class Unknown : IRuleScriptRuntime
    {
        public RuleScriptResult Run(string file, string function, RuleScriptContext context, Ew4Random random) => new(0);
    }
}
