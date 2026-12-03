using System.Text;
using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Persistence;

internal static class ExtensionPlanningChecks
{
    internal static int Run(string root)
    {
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) throw new InvalidOperationException(label); }
        var overrides = new Dictionary<string, byte[]>();
        bool absent = false;
        byte[] Read(string path)
        {
            if (absent && path == "rewrite/extension.json") throw new FileNotFoundException(path);
            return overrides.TryGetValue(path, out var bytes) ? bytes : File.ReadAllBytes(Path.Combine(root, "rewrite/data",
                path.StartsWith("data/", StringComparison.Ordinal) ? "legacy/" + path[5..] : path));
        }
        void Put(string path, object value) => overrides[path] = JsonSerializer.SerializeToUtf8Bytes(value, ExtensionLoader.Json);
        void Manifest(object value) { overrides.Clear(); Put("rewrite/extension.json", value); }
        void Scope(string label, bool trusted)
        {
            var content = new ClientContent(Read, ["conquest1.btl"]);
            var started = content.Start("conquest1", "fra");
            var rules = started.Rules;
            var world = started.Session.World;
            Check(PlanningScope.CanTrust(rules.Ai.Movement) == trusted, label + ": movement trust");
            using (PlanningScope.Begin(rules.Ai, rules.Production.Values.First(), rules.Turns, rules.Battle))
            {
                world.Validate();
                var query = PlanningScope.Queries(world);
                Check(query != null, label + ": independent read query scope unavailable");
                Check(ReferenceEquals(query, PlanningScope.Queries(world)), label + ": repeated index lookup");
            }
            Check(PlanningScope.Queries(world) == null, label + ": scope leaked");
            if (!absent) Check(content.Extensions.Enabled, label + ": content identity disabled");
            // Storage ownership must not grant validation/query trust to Mod callbacks.
            using (PlanningScope.Begin(rules.Ai, rules.Production.Values.First(), rules.Turns, rules.Battle, snapshots: true))
            {
                world.Validate();
                var copy = world.Copy();
                Check(copy.Cells is FrozenWorldCells, label + ": certified immutable snapshots unavailable");
                Check(PlanningScope.IsValidated(copy) == trusted, label + ": snapshot granted validation trust");
                Check(WorldSave.Encode(copy).SequenceEqual(WorldSave.Encode(world)), label + ": immutable copy changed world");
                int validations = 0; var token = new object();
                PlanningScope.Validate(token, () => validations++);
                PlanningScope.Validate(token, () => validations++);
                Check(validations == (trusted ? 1 : 2), label + ": full validation lost in snapshot scope");
            }
        }
        absent = true; Scope("absent", true); absent = false;
        Scope("builtin geography and map colors", true);
        Manifest(new { schema = 1, apiVersion = 3, geography = "rewrite/geography.json" });
        Scope("geography only", true);
        Manifest(new { schema = 1, apiVersion = 3, mapColors = "rewrite/map-colors.json" });
        Scope("presentation only", true);
        Manifest(new { schema = 1, apiVersion = 3, skills = new[] { "rewrite/test-skills.json" } });
        Put("rewrite/test-skills.json", new[] { new ExtensionSkill { Id = "test.passive" } });
        Scope("declarative skill", false);
        Manifest(new { schema = 1, apiVersion = 3, statuses = new[] { "rewrite/test-statuses.json" } });
        Put("rewrite/test-statuses.json", new[] { new ExtensionStatus { Id = "test.status" } });
        Scope("declarative status", false);
        Manifest(new { schema = 1, apiVersion = 3, scripts = new[] { "rewrite/test.lua" } });
        overrides["rewrite/test.lua"] = Encoding.UTF8.GetBytes("function value(ctx) return 1 end");
        Scope("declared script", false);
        Manifest(new { schema = 1, apiVersion = 3, skills = new[] { "rewrite/test-skills.json" } });
        Put("rewrite/test-skills.json", new[] { new ExtensionSkill { Id = "test.script",
            Effects = [new() { Script = "rewrite/test.lua", Function = "value" }] } });
        overrides["rewrite/test.lua"] = Encoding.UTF8.GetBytes("function value(ctx) return 1 end");
        Scope("implicit script dependency", false);
        overrides["rewrite/test.lua"] = Encoding.UTF8.GetBytes("function other(ctx) return 1 end");
        try { ExtensionLoader.Load(Read); throw new InvalidOperationException("Missing handler accepted"); }
        catch (RuleViolation) { checks++; }
        overrides.Remove("rewrite/test.lua");
        try { ExtensionLoader.Load(Read); throw new InvalidOperationException("Missing script accepted"); }
        catch (FileNotFoundException) { checks++; }

        var fixture = WorldChecks.Example().Copy();
        var actor = fixture.Units[0];
        var bus = new RuleEventBus(new Dictionary<string, ExtensionSkill>());
        var ai = new WorldAiRules { Movement = new() { Extensions = bus } };
        byte[] before = WorldSave.Encode(fixture);
        using (PlanningScope.Begin(ai))
        {
            fixture.Validate();
            var ownership = MovementOwnership.Move(fixture, new(fixture.Width, fixture.Height),
                fixture.Units.Where(u => u.Id != actor.Id).Select(u => u.Cell).ToArray(), [actor.Cell, 1], actor.Owner, new());
            var projected = PlanningScope.ProjectMovement(fixture, actor, 1, 0, ownership.Cells, ownership);
            var next = bus.Dispatch(projected, "unit.move_end", actor.Id, new(projected.RandomState));
            Check(ReferenceEquals(next, projected), "Empty dispatch replaced the world");
            Check(PlanningScope.IsMovementProjection(next), "Empty dispatch lost the movement proof");
            Check(PlanningScope.Queries(next) != null, "Empty dispatch lost the validation proof");
        }
        var changedRandom = bus.Dispatch(fixture, "unit.move_end", actor.Id, new(fixture.RandomState + 1));
        Check(!ReferenceEquals(changedRandom, fixture) && changedRandom.RandomState == fixture.RandomState + 1,
            "Empty dispatch lost an incoming random-state change");
        var skill = new ExtensionSkill { Id = "test.money", Effects = [new() { Event = "turn.start", Operation = "money", Value = 7 }] };
        bus = new(new Dictionary<string, ExtensionSkill> { [skill.Id] = skill });
        var bound = fixture with { Units = fixture.Units.Select(u => u.Id != actor.Id ? u : u with {
            Combatant = u.Combatant with { SkillSlots = [new(skill.Id, "money")] } }).ToArray() };
        Check(ReferenceEquals(bus.Dispatch(bound, "unit.move_end", actor.Id, new(bound.RandomState)), bound), "Unmatched effect copied world");
        var effective = bus.Dispatch(bound, "turn.start", actor.Id, new(bound.RandomState));
        Check(!ReferenceEquals(effective, bound) && effective.Factions.Single(f => f.Id == actor.Owner).Resources.Money
            == bound.Factions.Single(f => f.Id == actor.Owner).Resources.Money + 7, "Effective dispatch changed semantics");
        Check(effective.RandomState == bound.RandomState && before.SequenceEqual(WorldSave.Encode(fixture)), "Dispatch mutated source or RNG");
        var granted = bus.Dispatch(fixture, "turn.start", actor.Id, new(fixture.RandomState), grantedSlot: new(skill.Id, "grant"));
        Check(granted.Factions.Single(f => f.Id == actor.Owner).Resources.Money
            == fixture.Factions.Single(f => f.Id == actor.Owner).Resources.Money + 7, "Granted slot dispatch skipped");
        var missingSource = fixture with { Units = fixture.Units.Where(u => u.Id != actor.Id).ToArray() };
        var death = bus.Dispatch(missingSource, "turn.start", actor.Id, new(missingSource.RandomState),
            eventSource: bound.Units.Single(u => u.Id == actor.Id));
        Check(death.Factions.Single(f => f.Id == actor.Owner).Resources.Money
            == missingSource.Factions.Single(f => f.Id == actor.Owner).Resources.Money + 7, "Removed event source dispatch skipped");

        var mutable = fixture.Copy();
        using (PlanningScope.Begin(ai))
        {
            mutable.Validate();
            var ancestorQueries = PlanningScope.Queries(mutable);
            try
            {
                using var nested = PlanningScope.Begin(ai with { Movement = ai.Movement with {
                    Extensions = new(bus.Skills, new UnknownRuntime()) } });
                ((CellState[])mutable.Cells)[0] = mutable.Cells[0] with { Environment = -1 };
                throw new InvalidOperationException("nested exit");
            }
            catch (InvalidOperationException) { }
            Check(!ReferenceEquals(PlanningScope.Queries(mutable), ancestorQueries), "Untrusted exception retained ancestor queries");
            try { mutable.Validate(); throw new InvalidOperationException("Ancestor proof survived callback"); }
            catch (RuleViolation) { checks++; }
        }
        var unknown = ai with { Movement = ai.Movement with {
            Extensions = new RuleEventBus(new Dictionary<string, ExtensionSkill>(), new UnknownRuntime()) } };
        Check(!PlanningScope.CanSnapshotStep(unknown, new(), new()), "Unknown runtime claimed immutable inputs");
        var lua = new ExtensionScriptRuntime(new Dictionary<string, string> {
            ["rewrite/query.lua"] = "function value(ctx) return 0 end" });
        var nativeMovement = new ExtensionSkill { Id = "native.move", Effects = [new() { Event = "movement.modify", Value = 1 }] };
        var afterMovement = new ExtensionSkill { Id = "after.move", Effects = [new() { Event = "unit.move_end", Operation = "money",
            Script = "rewrite/query.lua", Function = "value" }] };
        var movementSkills = new Dictionary<string, ExtensionSkill> { [nativeMovement.Id] = nativeMovement, [afterMovement.Id] = afterMovement };
        var safeBus = new RuleEventBus(movementSkills, lua);
        var fullBus = new RuleEventBus(movementSkills, new ForwardingRuntime(lua));
        var mover = fixture.Units.Single(u => u.Owner == fixture.ActiveFaction) with { RemainingMovement = 6 };
        mover = mover with { Combatant = mover.Combatant with { Profile = mover.Combatant.Profile with { Grade = "0" },
            SkillSlots = [new(nativeMovement.Id, "native"), new(afterMovement.Id, "after")] } };
        var queryWorld = fixture with { Units = fixture.Units.Select(u => u.Id == mover.Id ? mover
            : u with { Combatant = u.Combatant with { Profile = u.Combatant.Profile with { Grade = "0" } } }).ToArray() };
        var queryRules = new WorldAiRules { Tactics = LegacyAiTactics.Rules(),
            ExperienceLevels = new Dictionary<string, int> { ["0"] = 0 }, Movement = new() { Extensions = safeBus } };
        Check(!PlanningScope.CanTrust(queryRules.Movement) && PlanningScope.CanReuseMovementRange(queryRules.Movement, mover.Combatant),
            "Pure range reuse was coupled to full extension trust");
        Check(!PlanningScope.CanReuseMovementRange(queryRules.Movement with { Extensions = fullBus }, mover.Combatant),
            "Unknown callback received a range reuse capability");
        byte[] queryInput = WorldSave.Encode(queryWorld);
        IReadOnlyList<AiCandidate<AiMoveCommand>> reused, full;
        IReadOnlyDictionary<string, long> reuseCounts, fullCounts;
        using (var measured = RuleMetrics.Begin())
        using (PlanningScope.Begin(queryRules, new(), new(), snapshots: true))
        { reused = WorldAi.TacticalMoveCandidates(queryWorld, mover.Id, queryRules); reuseCounts = measured.Counts(); }
        using (var measured = RuleMetrics.Begin())
        { full = WorldAi.TacticalMoveCandidates(queryWorld, mover.Id, queryRules with { Movement = queryRules.Movement with { Extensions = fullBus } }); fullCounts = measured.Counts(); }
        Check(JsonSerializer.Serialize(reused) == JsonSerializer.Serialize(full), "Pure range reuse changed candidate order or scores");
        Check(reuseCounts.GetValueOrDefault("ai.candidateSnapshotReuse") > 0, "Private candidate base was not exercised");
        Check(reuseCounts.GetValueOrDefault("ai.candidateRange.reuse") > 0 && fullCounts.GetValueOrDefault("ai.candidateRange.full") > 0,
            "Certified/full candidate paths were not exercised");
        Check(reuseCounts.GetValueOrDefault("lua.execute.calls") == fullCounts.GetValueOrDefault("lua.execute.calls"),
            "Range reuse skipped move-end Lua callbacks");
        Check(queryInput.SequenceEqual(WorldSave.Encode(queryWorld)), "Range simulation changed source world or RNG");
        var scriptedBudget = new RuleEventBus(new Dictionary<string, ExtensionSkill> {
            [nativeMovement.Id] = nativeMovement with { Effects = [new() { Event = "movement.modify", Script = "rewrite/query.lua", Function = "value" }] }
        }, lua);
        Check(!PlanningScope.CanReuseMovementRange(queryRules.Movement with { Extensions = scriptedBudget }, mover.Combatant),
            "Lua movement modifier lost its per-candidate invocations");
        var definitions = new[] {
            new ScriptedScenarioEvent { Id = "dependent", Condition = new() { Type = "event_completed", Key = "target" },
                Effects = [new() { Type = "state", Key = "scenario/check", Value = 1 }] },
            new ScriptedScenarioEvent { Id = "target", Effects = [new() { Type = "state", Key = "scenario/check", Value = 2 }] }
        };
        var eventWorld = fixture with { ScenarioEvents = definitions, ScenarioPlayerFaction = fixture.ActiveFaction };
        WorldState catalogWorld;
        using (PlanningScope.BeginSnapshots(true))
        {
            eventWorld.Validate(); catalogWorld = eventWorld.Copy(); catalogWorld.Validate();
            Check(catalogWorld.ScenarioEvents is ScenarioEventCatalog && catalogWorld.ScenarioEvents is not IList<ScriptedScenarioEvent>,
                "Event catalog exposed caller sequence writes");
            Check(ReferenceEquals(catalogWorld.ScenarioEvents, catalogWorld.Copy().ScenarioEvents), "Immutable event catalog was rebuilt");
            Check(WorldSave.Encode(catalogWorld).SequenceEqual(WorldSave.Encode(eventWorld)), "Catalog changed serialized event order or data");
        }
        definitions[1] = definitions[1] with { Id = "replacement" };
        catalogWorld.Validate();
        bool missingReference = false;
        try { ScenarioRules.ValidateDefinitions([catalogWorld.ScenarioEvents[0]]); }
        catch (RuleViolation e) when (e.Code == "scenario.condition") { missingReference = true; }
        Check(missingReference, "Frozen definition escaped its containing event-ID set");
        bool invalidHistory = false;
        try { ScenarioRules.Validate(catalogWorld with { TriggeredScenarioEvents = ["missing"] }); }
        catch (RuleViolation e) when (e.Code == "scenario.state") { invalidHistory = true; }
        Check(invalidHistory, "Catalog skipped dynamic event history validation");
        var mutableDefinition = new ScriptedScenarioEvent { Id = "creation", Condition = new() { Type = "event_completed", Key = "target" }, Effects = [new() { Type = "faction_create",
            Faction = "created", Name = "Created", Camp = "newcamp", TemplateFaction = "@player",
            Recruitment = new Dictionary<string, RecruitmentGrant> { ["offer"] = new() } }] };
        var complexWorld = fixture with { ScenarioEvents = [mutableDefinition, eventWorld.ScenarioEvents[0] with { Id = "target", Condition = new() }],
            ScenarioPlayerFaction = fixture.ActiveFaction };
        using (PlanningScope.BeginSnapshots(true))
        {
            complexWorld.Validate();
            var first = complexWorld.Copy(); var second = first.Copy();
            using (var metrics = RuleMetrics.Begin())
            {
                first.Validate(); second.Validate();
                Check(metrics.Counts().GetValueOrDefault("scenario.partialDefinitionHits") == 2,
                    "Owned complex event shells repeated their static definition validation");
            }
            Check(!ReferenceEquals(first.ScenarioEvents, second.ScenarioEvents), "Mutable event payload inherited immutable catalog sharing");
            var mutableGrants = (Dictionary<string, RecruitmentGrant>)first.ScenarioEvents[0].Effects[0].Recruitment!;
            mutableGrants["offer"] = new("");
            second.Validate();
            bool invalidDefinition = false;
            try { first.Validate(); } catch (RuleViolation e) when (e.Code == "scenario.effect") { invalidDefinition = true; }
            Check(invalidDefinition, "Catalog skipped mutable complex definition validation");
            bool invalidClone = false;
            var clone = second.ScenarioEvents[0] with { Condition = new() { Type = "invalid" } };
            try { ScenarioRules.ValidateDefinitions([clone, second.ScenarioEvents[1]]); }
            catch (RuleViolation e) when (e.Code == "scenario.condition") { invalidClone = true; }
            Check(invalidClone, "A record clone inherited an owned event-shell certificate");
        }
        var mutableVictory = new ScriptedScenarioEvent { Id = "victory", Effects = [new() {
            Type = "victory_rules", VictoryRules = new() { Win = new() { Type = "cells_owned", Cells = new[] { 0 } } } }] };
        var ownedVictory = ScenarioRules.Copy(mutableVictory);
        ScenarioRules.ValidateDefinitions([ownedVictory]);
        var victoryCopy = ScenarioRules.Copy(ownedVictory);
        ((int[])ownedVictory.Effects[0].VictoryRules!.Win.Cells)[0] = -1;
        ScenarioRules.ValidateDefinitions([victoryCopy]);
        bool rejectedVictory = false;
        try { ScenarioRules.ValidateDefinitions([ownedVictory]); }
        catch (RuleViolation e) when (e.Code == "extension.victory") { rejectedVictory = true; }
        Check(rejectedVictory, "An owned shell concealed an in-place victory payload mutation");
        var mutableCommander = new ScriptedScenarioEvent { Id = "commander", Effects = [new() {
            Type = "commander_assign", Unit = "unit", Commander = "general", CommanderTemplate = new() {
                Definition = new() { Id = "general", Stars = new Dictionary<string, int> { ["infantry"] = 1 } } } }] };
        var ownedCommander = ScenarioRules.Copy(mutableCommander);
        ScenarioRules.ValidateDefinitions([ownedCommander]);
        var commanderCopy = ScenarioRules.Copy(ownedCommander);
        ((Dictionary<string, int>)ownedCommander.Effects[0].CommanderTemplate!.Definition.Stars)["infantry"] = -1;
        ScenarioRules.ValidateDefinitions([commanderCopy]);
        bool rejectedCommander = false;
        try { ScenarioRules.ValidateDefinitions([ownedCommander]); }
        catch (RuleViolation) { rejectedCommander = true; }
        Check(rejectedCommander, "An owned shell concealed an in-place commander payload mutation");
        foreach (int count in new[] { 10, 100, 1000 })
        {
            var events = Enumerable.Range(0, count).Select(i => mutableDefinition with {
                Id = "complex." + i, Condition = new() }).ToArray();
            var catalog = ScenarioEventCatalog.Copy(events);
            using var metrics = RuleMetrics.Begin();
            for (int i = 0; i < 4; i++) ScenarioRules.ValidateDefinitions(catalog);
            Check(metrics.Counts().GetValueOrDefault("scenario.partialDefinitionHits") == 4L * count,
                "Mixed mutable payloads lost their static shell certificates at event scale " + count);
            ((Dictionary<string, RecruitmentGrant>)catalog[count - 1].Effects[0].Recruitment!)["offer"] = new("");
            bool rejectedPayload = false;
            try { ScenarioRules.ValidateDefinitions(catalog); }
            catch (RuleViolation e) when (e.Code == "scenario.effect") { rejectedPayload = true; }
            Check(rejectedPayload, "Scaled partial catalog concealed mutable recruitment at event scale " + count);
        }
        using (PlanningScope.BeginSnapshots(true))
        {
            Check(PlanningScope.FrozenSnapshots, "Snapshot-only scope unavailable");
            Check(!PlanningScope.IsValidated(fixture), "Snapshot-only scope retained a proof");
            using (PlanningScope.Begin(unknown, new(), new(), snapshots: true))
                Check(!PlanningScope.FrozenSnapshots && fixture.Copy().Cells is CellState[], "Unknown callback inherited immutable inputs");
            using (PlanningScope.Suspend())
                Check(!PlanningScope.FrozenSnapshots, "Explicit suspension inherited snapshots");
            Check(PlanningScope.FrozenSnapshots, "Nested suspension damaged parent ownership");
        }
        foreach (int count in new[] { 10, 100, 1000 })
        {
            var scripted = fixture with { ScenarioPlayerFaction = fixture.ActiveFaction,
                ScenarioEvents = Enumerable.Range(0, count).Select(i => new ScriptedScenarioEvent { Id = "event." + i,
                    Effects = [new() { Type = "state", Key = "scenario/check", Value = i }] }).ToArray() };
            using (PlanningScope.BeginSnapshots(true))
            {
                var owned = scripted.Copy();
                using var counts = RuleMetrics.Begin();
                for (int i = 0; i < 4; i++) owned.Validate();
                Check(counts.Counts().GetValueOrDefault("scenario.catalogDefinitionHits") == 4L * count
                    && counts.Counts().GetValueOrDefault("scenario.frozenDefinitionHits") == 0,
                    "Immutable catalog repeated per-definition checks at event scale " + count);
                Check(!PlanningScope.IsValidated(owned), "Event catalog granted a whole-world proof");
            }
        }
        var referenced = fixture with { ScenarioPlayerFaction = fixture.ActiveFaction,
            ScenarioEvents = [new() { Id = "references", Condition = new() { Type = "cells_owned", Cells = [1] },
                Effects = [new() { Type = "heal", Unit = fixture.Units[0].Id, Cells = [1], Value = 1 }] }] };
        using (PlanningScope.BeginSnapshots(true))
        {
            var owned = referenced.Copy(); owned.Validate();
            using (var metrics = RuleMetrics.Begin())
            {
                owned.Validate(); owned.Copy().Validate();
                Check(metrics.Counts().GetValueOrDefault("scenario.locationReferenceReuse") == 2,
                    "Location-only references did not survive an owned candidate copy");
            }
            var changed = owned.Cells.ToArray();
            changed[1] = changed[1] with { Owner = null, Terrain = changed[1].Terrain with { Barrier = TerrainBarrier.Mountain } };
            var invalid = owned with { Cells = FrozenWorldCells.Copy(changed) };
            bool invalidLocation = false;
            try { ScenarioRules.Validate(invalid); } catch (RuleViolation e) when (e.Code == "scenario.reference") { invalidLocation = true; }
            Check(invalidLocation, "Changed owned terrain inherited old location proof");
            bool missingFaction = false;
            var targets = owned.ScenarioEvents[0] with { Condition = new() { Type = "faction_exists", Faction = "missing" } };
            var unknownTarget = owned with { ScenarioEvents = ScenarioEventCatalog.Copy([targets]) };
            try { ScenarioRules.Validate(unknownTarget); } catch (RuleViolation e) when (e.Code == "scenario.reference") { missingFaction = true; }
            Check(missingFaction, "Location ownership hid unknown faction targets");
            var mutableCells = owned.Cells.ToArray();
            var mutableWorld = owned with { Cells = Array.AsReadOnly(mutableCells) };
            mutableWorld.Validate(); mutableCells[1] = changed[1];
            bool mutatedWrapper = false;
            try { ScenarioRules.Validate(mutableWorld); } catch (RuleViolation e) when (e.Code == "scenario.reference") { mutatedWrapper = true; }
            Check(mutatedWrapper, "Read-only caller wrapper received a location proof");
            var blocked = owned.Cells.ToArray();
            blocked[1] = blocked[1] with { Owner = null, Terrain = blocked[1].Terrain with { Barrier = TerrainBarrier.Mountain } };
            var airReference = owned with { Cells = FrozenWorldCells.Copy(blocked), UnitLayers = new() { Enabled = true },
                ScenarioEvents = ScenarioEventCatalog.Copy([new() { Id = "air", Condition = new() { Type = "unit_at", Unit = "declared", Cells = [1] } }]) };
            ScenarioRules.Validate(airReference);
            bool landRejected = false;
            try { ScenarioRules.Validate(airReference with { UnitLayers = null }); }
            catch (RuleViolation e) when (e.Code == "scenario.reference") { landRejected = true; }
            Check(landRejected, "Layered active-cell proof hid land traversal constraints");
            var profileId = fixture.Units[0].Combatant.Profile.Id;
            var layers = new Dictionary<string, UnitLayerProfile> { [profileId] = new() { Layer = "air" } };
            var spawn = airReference with { UnitLayers = new() { Enabled = true, Profiles = layers },
                ScenarioEvents = ScenarioEventCatalog.Copy([new() { Id = "spawn", Effects = [new() { Type = "unit_spawn",
                    Unit = "new.unit", Profile = profileId, Cells = [1], UnitTemplate = new(fixture.Units[0].Combatant, new()) }] }]) };
            ScenarioRules.Validate(spawn); ScenarioRules.Validate(spawn);
            layers[profileId] = new() { Layer = "surface" };
            bool templateRejected = false;
            try { ScenarioRules.Validate(spawn); }
            catch (RuleViolation e) when (e.Code == "scenario.reference") { templateRejected = true; }
            Check(templateRejected, "Location proof hid a mutable template-layer policy");
            var capitalCells = owned.Cells.ToArray(); capitalCells[1] = capitalCells[1] with { BuildingKind = "city", BuildingLevel = 1 };
            var homeland = owned with { Cells = FrozenWorldCells.Copy(capitalCells), ScenarioEvents = ScenarioEventCatalog.Copy([
                new() { Id = "homeland", Effects = [new() { Type = "faction_homeland", Cells = [1] }] }]) };
            ScenarioRules.Validate(homeland);
            capitalCells[1] = capitalCells[1] with { BuildingKind = null, BuildingLevel = 0 };
            bool buildingRejected = false;
            try { ScenarioRules.Validate(homeland with { Cells = FrozenWorldCells.Copy(capitalCells) }); }
            catch (RuleViolation e) when (e.Code == "scenario.homeland") { buildingRejected = true; }
            Check(buildingRejected, "Building removal inherited an owned homeland proof");
        }
        foreach (int eventCount in new[] { 10, 100, 1000 })
        {
            var repeated = referenced with { ScenarioEvents = Enumerable.Range(0, eventCount).Select(i =>
                referenced.ScenarioEvents[0] with { Id = "ref."+i }).ToArray() };
            using (PlanningScope.BeginSnapshots(true))
            {
                var owned = repeated.Copy();
                using var metrics = RuleMetrics.Begin();
                owned.Validate(); owned.Validate();
                Check(metrics.Counts().GetValueOrDefault("scenario.locationReferenceScans") == 1
                    && metrics.Counts().GetValueOrDefault("scenario.locationReferenceReuse") == 1,
                    "Location scans scale with unchanged event references at " + eventCount);
            }
        }
        foreach (int count in new[] { 1000, 10000, 50000 })
        {
            var values = Enumerable.Range(0, count).Select(i => fixture.Cells[i % fixture.Cells.Count]).ToArray();
            var expanded = fixture with { Width = count, Height = 1, Cells = Array.AsReadOnly(values) };
            using var metrics = RuleMetrics.Begin();
            WorldState frozen;
            using (PlanningScope.BeginSnapshots(true))
            {
                expanded.Validate();
                frozen = expanded.Copy();
                for (int i = 0; i < 8; i++)
                    Check(ReferenceEquals(frozen.Cells, frozen.Copy().Cells), "Immutable cells cloned at scale " + count);
                Check(!PlanningScope.IsValidated(frozen), "Snapshot-only scope gained a world proof at scale " + count);
                var counts = metrics.Counts();
                Check(counts.GetValueOrDefault("world.cells.frozenCreated") == 1
                    && counts.GetValueOrDefault("world.cells.frozenReused") == 8, "Snapshot work grew with copy count at scale " + count);
                var unchanged = new OwnershipBuffer(frozen.Cells);
                unchanged.SetOwner(0, frozen.Cells[0].Owner);
                Check(ReferenceEquals(unchanged.Seal(), frozen.Cells), "Unchanged ownership cloned the map at scale " + count);
                bool sealedWrite = false;
                try { unchanged.SetOwner(0, "missing"); } catch (InvalidOperationException) { sealedWrite = true; }
                Check(sealedWrite, "Sealed ownership retained a write capability");
                var changed = new OwnershipBuffer(frozen.Cells);
                changed.SetOwner(0, "missing");
                var transferred = frozen with { Cells = changed.Seal() };
                Check(transferred.Cells is FrozenWorldCells && frozen.Cells[0].Owner != "missing", "Ownership transfer mutated its base");
                bool rejected = false;
                try { transferred.Validate(); } catch (RuleViolation e) when (e.Code == "world.cell") { rejected = true; }
                Check(rejected, "Transferred ownership skipped dynamic faction validation");
            }
            var mutableBuffer = new OwnershipBuffer(expanded.Cells);
            values[0] = values[0] with { Owner = "missing" };
            Check(mutableBuffer[0].Owner != "missing", "Mutable input was lazily aliased at scale " + count);
            frozen.Validate();
            Check(frozen.Cells[0].Owner != "missing", "Caller wrapper mutation leaked at scale " + count);
            Check(frozen.Copy().Cells is CellState[], "Public copy lost array compatibility at scale " + count);
        }
        return checks;
    }

    private sealed class UnknownRuntime : IRuleScriptRuntime
    {
        public RuleScriptResult Run(string file, string function, RuleScriptContext context, Ew4Random random) => new(0);
    }
    private sealed class ForwardingRuntime(IRuleScriptRuntime inner) : IRuleScriptRuntime
    {
        public RuleScriptResult Run(string file, string function, RuleScriptContext context, Ew4Random random) => inner.Run(file, function, context, random);
    }
}
