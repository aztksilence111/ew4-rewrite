using Ew4.Core;
using MoonSharp.Interpreter;
using System.Text.Json;
using System.Runtime.CompilerServices;

namespace Ew4.Legacy;

// Each invocation gets a fresh interpreter; persistent state is returned explicitly.
public sealed class ExtensionScriptRuntime : IRuleScriptRuntime
{
    // Lua receives copied tables and explicit results, never the CLR backing list.
    bool IRuleScriptRuntime.SupportsImmutableWorldCells => true;
    bool IRuleScriptRuntime.SupportsPlanningQueries => true;
    [ThreadStatic]
    private static ConditionBatch? conditionBatch;
    // Results contain values/read proofs, never interpreters. Runtime identity
    // binds them to owned bytecode; thread keys keep callers isolated.
    private readonly ConditionalWeakTable<Thread, List<ConditionCache>> conditionCaches = new();

    IDisposable IRuleScriptRuntime.BeginScenarioConditionBatch() => new ConditionBatch(this);

    bool IRuleScriptRuntime.TestScenarioCondition(string file, string function, long value, WorldState world, string playerCamp)
    {
        var batch = conditionBatch;
        bool canCache = batch?.Runtime == this;
        var key = (file, function, value, playerCamp);
        var results = canCache ? batch!.Results(world) : null;
        if (results != null && results.Results.TryGetValue(key, out var alternatives))
        {
            for (int i = 0; i < alternatives.Count; i++)
            {
                var cached = alternatives[i];
                if (cached.Matches(world))
                {
                    if (i > 0) { alternatives.RemoveAt(i); alternatives.Insert(0, cached); }
                    RuleMetrics.Count("lua.conditionCacheHits"); return cached.Value;
                }
            }
            RuleMetrics.Count("lua.conditionDependencyMisses");
        }
        RuleMetrics.Count("lua.conditionExecutions");

        var trace = canCache ? new ConditionTrace() : null;
        RuleScriptResult Evaluate(ConditionTrace? reads) => Execute(file, function,
            new("scenario.condition", null, null, 1, world.Round, value, world.ExtensionState, world, playerCamp),
            new Ew4Random(world.RandomState), false, reads);
        bool result;
        try { result = Evaluate(trace).Value != 0; }
        catch (RuleViolation error) when (trace != null && !trace.FullState
            && (trace.RetryWithFullState || error.Code == "extension.lua_budget"))
        {
            // A condition has no externally committed side effects or RNG. Table
            // introspection runs again with the original plain table and budget.
            RuleMetrics.Count("lua.conditionFullStateFallbacks");
            trace = new ConditionTrace(fullState: true);
            var counters = world.ExtensionState.ToArray();
            trace.Read(world, w => counters.SequenceEqual(w.ExtensionState));
            result = Evaluate(trace).Value != 0;
        }
        if (trace?.CanReuse == true)
        {
            batch!.MakeRoom(results!);
            if (!results!.Results.TryGetValue(key, out alternatives))
            {
                results.Results[key] = alternatives = new();
                results.KeyOrder.Enqueue(key);
            }
            // Retain the original-world result while exploring different candidate
            // worlds. Each alternative still checks all captured read dependencies.
            if (alternatives.Count == 4) { alternatives.RemoveAt(3); results.EntryCount--; }
            alternatives.Insert(0, new(result, trace.Dependencies.ToArray()));
            results.EntryCount++;
        }
        else if (trace?.CanReuse == false) RuleMetrics.Count("lua.conditionUncacheable");
        return result;
    }

    private sealed class ConditionTrace(bool fullState = false)
    {
        internal bool FullState { get; } = fullState;
        internal bool RetryWithFullState { get; private set; }
        internal void RequireFullState()
        {
            RetryWithFullState = true;
            throw new ScriptRuntimeException("Condition table observation requires the plain state table");
        }
        internal bool CanReuse { get; private set; } = true;
        internal List<Func<WorldState, bool>> Dependencies { get; } = new();
        internal void ReadState(WorldState world, string key) => Read(world,
            w => w.ExtensionState.TryGetValue(key, out long number) ? (object)number : null);
        internal void ReadIdentities(WorldState world, string field)
        {
            if (!CanReuse) return;
            if (Dependencies.Count >= 256) { CanReuse = false; return; }
            IEnumerable<string> Ids(WorldState w) => field == "unitIds" ? w.Units.Select(u => u.Id)
                : field == "factionIds" ? w.Factions.Select(f => f.Id) : w.Commanders.Select(c => c.Id);
            var snapshot = Ids(world).ToArray();
            Dependencies.Add(next => snapshot.SequenceEqual(Ids(next)));
        }
        internal void Read(WorldState world, Func<WorldState, object?> read)
        {
            if (!CanReuse) return;
            if (Dependencies.Count >= 256) { CanReuse = false; return; }
            object? snapshot = read(world);
            Dependencies.Add(next => Equals(snapshot, read(next)));
        }

        internal void Guard(Table table, DynValue key, DynValue value)
        {
            if (value.Type != DataType.ClrFunction) return;
            var callback = value.Callback.ClrCallback;
            table.Set(key, DynValue.NewCallback((context, arguments) =>
            {
                CanReuse = false;
                return callback(context, arguments);
            }, value.Callback.Name));
        }
    }

    private sealed record CachedCondition(bool Value, IReadOnlyList<Func<WorldState, bool>> Dependencies)
    {
        internal bool Matches(WorldState world) => Dependencies.All(read => read(world));
    }

    private sealed record UnitConditionValue(UnitState Unit, string Camp, int MaximumHealth, int MaximumRange, string Statuses);
    private static UnitState? FindUnit(WorldState world, string id) => PlanningScope.Queries(world) is { } queries
        ? queries.Units.GetValueOrDefault(id) : world.Units.SingleOrDefault(u => u.Id == id);
    private static CommanderRuntime? FindCommander(WorldState world, string id) => PlanningScope.Queries(world) is { } queries
        ? queries.Commanders.GetValueOrDefault(id) : world.Commanders.SingleOrDefault(c => c.Id == id);
    private static FactionState? FindFaction(WorldState world, string id) => PlanningScope.Queries(world) is { } queries
        ? queries.Factions.GetValueOrDefault(id) : world.Factions.SingleOrDefault(f => f.Id == id);
    private static object? ConditionUnit(WorldState world, string id)
    {
        var unit = FindUnit(world, id);
        return unit == null ? null : new UnitConditionValue(unit, FindFaction(world, unit.Owner)!.Camp,
            unit.Combatant.MaximumHealth, unit.Combatant.MaximumRange,
            JsonSerializer.Serialize(unit.Combatant.Statuses.Select(s => new { s.Id, s.RemainingTurns, s.Stacks, s.Level })));
    }

    private sealed class ConditionCache
    {
        internal readonly Dictionary<(string File, string Function, long Value, string Camp), List<CachedCondition>> Results = new();
        internal readonly Queue<(string File, string Function, long Value, string Camp)> KeyOrder = new();
        internal int EntryCount;
        internal int Width, Height;
        internal string? PlayerFaction;
    }

    private sealed class ConditionBatch : IDisposable
    {
        private readonly ConditionBatch? previous;
        private readonly List<ConditionCache> contexts;
        internal ExtensionScriptRuntime Runtime { get; }
        private bool HasCapacity => contexts.Sum(context => context.EntryCount) < 1024;

        internal void MakeRoom(ConditionCache current)
        {
            if (HasCapacity) return;
            // Cross-round proofs stay bounded by the existing 1024-entry limit.
            // Reclaim a cold context first, otherwise a key and all alternatives;
            // a full cache must not permanently stop accepting new proofs.
            for (int i = contexts.Count - 1; i >= 0 && !HasCapacity; i--)
            {
                if (ReferenceEquals(contexts[i], current)) continue;
                contexts.RemoveAt(i);
                RuleMetrics.Count("lua.conditionCacheEvictedContexts");
            }
            if (!HasCapacity)
            {
                var victim = current.KeyOrder.Dequeue();
                current.EntryCount -= current.Results[victim].Count;
                current.Results.Remove(victim);
                RuleMetrics.Count("lua.conditionCacheEvictedKeys");
            }
        }

        internal ConditionBatch(ExtensionScriptRuntime runtime)
        {
            Runtime = runtime;
            previous = conditionBatch;
            contexts = previous?.Runtime == runtime ? previous.contexts
                : runtime.conditionCaches.GetValue(Thread.CurrentThread, _ => new());
            conditionBatch = this;
        }

        internal ConditionCache Results(WorldState world)
        {
            using var lookup = RuleMetrics.Measure("lua.conditionLookup");
            for (int i = 0; i < contexts.Count; i++)
            {
                var found = contexts[i];
                if (found.PlayerFaction == world.ScenarioPlayerFaction
                    && found.Width == world.Width && found.Height == world.Height)
                {
                    if (i > 0) { contexts.RemoveAt(i); contexts.Insert(0, found); }
                    return found;
                }
            }
            // Separate bounded context snapshots prevent a temporary candidate's
            // counters or identity set from evicting all original-world results.
            RuleMetrics.Count("lua.conditionContextMisses");
            if (contexts.Count == 16) contexts.RemoveAt(15);
            // Round/phase are tracked reads, so changing an unread scheduling
            // field need not reload every independent condition's interpreter.
            var cache = new ConditionCache { Width = world.Width, Height = world.Height,
                PlayerFaction = world.ScenarioPlayerFaction };
            contexts.Insert(0, cache);
            return cache;
        }

        public void Dispose()
        {
            conditionBatch = previous;
        }
    }

    private readonly IReadOnlyDictionary<string, byte[]> chunks;
    public ExtensionScriptRuntime(IReadOnlyDictionary<string, string> sources)
    {
        var compiled = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var pair in sources)
        {
            try
            {
                var compiler = NewScript();
                var chunk = compiler.LoadString(pair.Value, null, pair.Key);
                using var stream = new MemoryStream();
                compiler.Dump(chunk, stream);
                compiled.Add(pair.Key, stream.ToArray());
            }
            catch (InterpreterException e) { throw new RuleViolation("extension.lua_syntax", pair.Key + ": " + e.DecoratedMessage); }
        }
        chunks = compiled;
    }
    private static Script NewScript() => new(CoreModules.Basic | CoreModules.Table | CoreModules.String | CoreModules.Math)
    { Options = { DebugPrint = _ => { } } };

    private readonly HashSet<(string File, string Function)> validatedHandlers = new();
    public void ValidateHandler(string file, string function)
    {
        // Validation uses this runtime's private compiled bytes and a fixed,
        // detached context. Runtime calls still receive a fresh VM every time.
        lock (validatedHandlers)
        {
            if (validatedHandlers.Contains((file, function)))
            { RuleMetrics.Count("content.lua.handlerValidationReuse"); return; }
            Execute(file, function, new("validation", null, null, 1, 1, 0, new Dictionary<string, long>()), new(1), true);
            if (validatedHandlers.Count < 4096) validatedHandlers.Add((file, function));
        }
    }
    public RuleScriptResult Run(string file, string function, RuleScriptContext context, Ew4Random random) => Execute(file, function, context, random, false);
    private RuleScriptResult Execute(string file, string function, RuleScriptContext context, Ew4Random random, bool validateOnly, ConditionTrace? trace = null)
    {
        using var diagnostic = RuleMetrics.Measure("lua.execute");
        using var sourceDiagnostic = RuleMetrics.MeasureAttributed("lua.execute");
        if (!chunks.TryGetValue(file, out var chunk)) throw new RuleViolation("extension.lua_missing", file);
        Script script;
        using (RuleMetrics.Measure("lua.newScript")) script = NewScript();
        using var contextDiagnostic = RuleMetrics.Measure("lua.context");
        foreach (string name in new[] { "load", "loadstring", "loadfile", "dofile", "require" }) script.Globals.Set(name, DynValue.Nil);
        var math = script.Globals.Get("math").Table;
        math.Set("random", DynValue.Nil); math.Set("randomseed", DynValue.Nil);
        // Remove native bulk allocation helpers that bypass the VM instruction counter.
        var strings = script.Globals.Get("string").Table;
        foreach (string name in new[] { "rep", "format", "gsub" }) strings.Set(name, DynValue.Nil);
        script.Globals.Get("table").Table.Set("concat", DynValue.Nil);
        var ctx = new Table(script);
        Dictionary<string, Func<DynValue>>? lazyFields = trace is { FullState: false } ? new(StringComparer.Ordinal) : null;
        ctx.Set("event", DynValue.NewString(context.Event)); ctx.Set("level", DynValue.NewNumber(context.Level));
        ctx.Set("round", DynValue.NewNumber(context.Round)); ctx.Set("value", DynValue.NewNumber(context.Value));
        ctx.Set("distance", context.Distance.HasValue ? DynValue.NewNumber(context.Distance.Value) : DynValue.Nil);
        ctx.Set("sourceType", context.SourceType == null ? DynValue.Nil : DynValue.NewString(context.SourceType));
        ctx.Set("targetType", context.TargetType == null ? DynValue.Nil : DynValue.NewString(context.TargetType));
        ctx.Set("targetCell", context.TargetCell.HasValue ? DynValue.NewNumber(context.TargetCell.Value) : DynValue.Nil);
        ctx.Set("stacks", DynValue.NewNumber(context.Stacks)); ctx.Set("remainingTurns", DynValue.NewNumber(context.RemainingTurns));
        Table Combatant(Combatant? unit)
        {
            var t = new Table(script);
            if (unit == null) return t;
            t.Set("health", DynValue.NewNumber(unit.Health)); t.Set("maxHealth", DynValue.NewNumber(unit.MaximumHealth));
            t.Set("maximumRange", DynValue.NewNumber(unit.MaximumRange));
            t.Set("category", DynValue.NewString(unit.Profile.Category)); t.Set("profile", DynValue.NewString(unit.Profile.Id));
            t.Set("primaryType", DynValue.NewString(unit.Profile.TypeRules?.PrimaryType ?? unit.Profile.Category));
            var types = new Table(script);
            foreach (string id in UnitTypes.Ids(unit.Profile)) types.Append(DynValue.NewString(id));
            t.Set("types", DynValue.NewTable(types));
            var mains = new Table(script);
            foreach (string id in unit.Profile.TypeRules?.PrimaryTypes ?? new[] { unit.Profile.TypeRules?.PrimaryType ?? unit.Profile.Category })
                mains.Append(DynValue.NewString(id));
            t.Set("primaryTypes", DynValue.NewTable(mains));
            t.Set("atSea", DynValue.NewBoolean(unit.AtSea));
            t.Set("morale", DynValue.NewNumber(unit.Morale));
            t.Set("building", unit.BuildingKind == null ? DynValue.Nil : DynValue.NewString(unit.BuildingKind));
            if (unit.RuleLocation is { } site)
            {
                t.Set("cell", DynValue.NewNumber(site.Cell));
                t.Set("terrain", DynValue.NewString(site.Terrain));
                t.Set("building", site.Building == null ? DynValue.Nil : DynValue.NewString(site.Building));
                t.Set("buildingLevel", DynValue.NewNumber(site.BuildingLevel));
                t.Set("installation", site.Installation == null ? DynValue.Nil : DynValue.NewString(site.Installation));
            }
            var statuses = new Table(script);
            foreach (var status in unit.Statuses)
            {
                var saved = new Table(script);
                saved.Set("turns", DynValue.NewNumber(status.RemainingTurns)); saved.Set("stacks", DynValue.NewNumber(status.Stacks));
                saved.Set("level", DynValue.NewNumber(status.Level)); statuses.Set(status.Id, DynValue.NewTable(saved));
            }
            t.Set("statuses", DynValue.NewTable(statuses));
            t.Set("has_tag", DynValue.NewCallback((_, args) => DynValue.NewBoolean(unit.Profile.Traits.Contains(args[args.Count - 1].String))));
            return t;
        }
        ctx.Set("source", DynValue.NewTable(Combatant(context.Source))); ctx.Set("target", DynValue.NewTable(Combatant(context.Target)));
        ctx.Set("playerCamp", context.PlayerCamp == null ? DynValue.Nil : DynValue.NewString(context.PlayerCamp));
        ctx.Set("sourceId", context.SourceId == null ? DynValue.Nil : DynValue.NewString(context.SourceId));
        ctx.Set("targetId", context.TargetId == null ? DynValue.Nil : DynValue.NewString(context.TargetId));
        ctx.Set("skillId", context.SkillId == null ? DynValue.Nil : DynValue.NewString(context.SkillId));
        ctx.Set("instanceId", context.InstanceId == null ? DynValue.Nil : DynValue.NewString(context.InstanceId));
        ctx.Set("itemId", context.ItemId == null ? DynValue.Nil : DynValue.NewString(context.ItemId));
        if (context.World is WorldState world)
        {
            ctx.Set("width", DynValue.NewNumber(world.Width)); ctx.Set("height", DynValue.NewNumber(world.Height));
            ctx.Set("activeFaction", DynValue.NewString(world.ActiveFaction));
            ctx.Set("phase", DynValue.NewString(world.Phase.ToString()));
            ctx.Set("playerFaction", world.ScenarioPlayerFaction == null ? DynValue.Nil : DynValue.NewString(world.ScenarioPlayerFaction));
            Table Ids(IEnumerable<string> ids)
            { var t = new Table(script); int i = 1; foreach (var id in ids) t.Set(i++, DynValue.NewString(id)); return t; }
            void IdentityField(string name, Func<IEnumerable<string>> values)
            {
                if (lazyFields != null) lazyFields.Add(name, () => DynValue.NewTable(Ids(values())));
                else ctx.Set(name, DynValue.NewTable(Ids(values())));
            }
            IdentityField("unitIds", () => world.Units.Select(u => u.Id));
            IdentityField("factionIds", () => world.Factions.Select(f => f.Id));
            IdentityField("commanderIds", () => world.Commanders.Select(c => c.Id));
            ctx.Set("relation", DynValue.NewCallback((_, args) =>
            {
                string first = args[args.Count - 2].String, second = args[args.Count - 1].String;
                trace?.Read(world, w => w.Factions.Any(f => f.Id == first) && w.Factions.Any(f => f.Id == second)
                    ? WorldDiplomacy.Relation(w, first, second) : null);
                return world.Factions.Any(f => f.Id == first) && world.Factions.Any(f => f.Id == second)
                    ? DynValue.NewString(WorldDiplomacy.Relation(world, first, second)) : DynValue.Nil;
            }));
            ctx.Set("event_count", DynValue.NewCallback((_, args) =>
            {
                string id = args[args.Count - 1].String;
                trace?.Read(world, w => w.ScenarioEventProgress.TryGetValue(id, out var value) ? value.Occurrences
                    : w.TriggeredScenarioEvents.Contains(id) ? 1 : 0);
                return DynValue.NewNumber(world.ScenarioEventProgress.TryGetValue(id, out var progress) ? progress.Occurrences
                    : world.TriggeredScenarioEvents.Contains(id) ? 1 : 0);
            }));
            ctx.Set("unit_destroyed", DynValue.NewCallback((_, args) => {
                string id = args[args.Count - 1].String;
                trace?.Read(world, w => w.DestroyedScenarioUnits.Contains(id));
                return DynValue.NewBoolean(world.DestroyedScenarioUnits.Contains(id)); }));
            ctx.Set("commander_dead", DynValue.NewCallback((_, args) => {
                string id = args[args.Count - 1].String;
                trace?.Read(world, w => w.DeadScenarioCommanders.Contains(id));
                return DynValue.NewBoolean(world.DeadScenarioCommanders.Contains(id)); }));
            ctx.Set("commander", DynValue.NewCallback((_, args) =>
            {
                string id = args[args.Count - 1].String;
                object? Read(WorldState w) => FindCommander(w, id) is { } c
                    ? (c.Id, c.Owner, c.DefinitionId, c.Withdrawn, c.Rank.Level, c.Title.Level) : null;
                trace?.Read(world, Read);
                var commander = FindCommander(world, id);
                if (commander == null) return DynValue.Nil;
                var t = new Table(script); t.Set("id", DynValue.NewString(commander.Id)); t.Set("owner", DynValue.NewString(commander.Owner));
                t.Set("definition", commander.DefinitionId == null ? DynValue.Nil : DynValue.NewString(commander.DefinitionId));
                t.Set("withdrawn", DynValue.NewBoolean(commander.Withdrawn)); t.Set("rank", DynValue.NewNumber(commander.Rank.Level));
                t.Set("title", DynValue.NewNumber(commander.Title.Level)); return DynValue.NewTable(t);
            }));
            ctx.Set("cell", DynValue.NewCallback((_, args) =>
            {
                double raw = args[args.Count - 1].Number;
                if (!double.IsFinite(raw) || raw != Math.Truncate(raw) || raw < 0 || raw >= world.Cells.Count) throw new ScriptRuntimeException("Invalid cell index");
                int index = (int)raw;var cell = world.Cells[index];var t = new Table(script);
                // CellState is immutable; camp is resolved separately and can change
                // without changing the cell's owner or object identity.
                trace?.Read(world, w => (w.Cells[index], w.Cells[index].Owner is { } owner
                    ? FindFaction(w, owner)!.Camp : null));
                t.Set("id", DynValue.NewNumber(index)); t.Set("owner", cell.Owner == null ? DynValue.Nil : DynValue.NewString(cell.Owner));
                t.Set("camp", cell.Owner == null ? DynValue.Nil : DynValue.NewString(FindFaction(world, cell.Owner)!.Camp));
                t.Set("kind", cell.BuildingKind == null ? DynValue.Nil : DynValue.NewString(cell.BuildingKind));
                t.Set("level", DynValue.NewNumber(cell.BuildingLevel));t.Set("objective", DynValue.NewBoolean(cell.Objective));
                t.Set("name", cell.Name == null ? DynValue.Nil : DynValue.NewString(cell.Name));
                t.Set("environment", DynValue.NewNumber(cell.Environment));
                t.Set("installation", cell.InstallationKind == null ? DynValue.Nil : DynValue.NewString(cell.InstallationKind));
                t.Set("active", DynValue.NewBoolean(cell.Terrain.Active));t.Set("sea", DynValue.NewBoolean(cell.Terrain.Sea));return DynValue.NewTable(t);
            }));
            ctx.Set("unit", DynValue.NewCallback((_, args) =>
            {
                string id = args[args.Count - 1].String;var unit = FindUnit(world, id);
                trace?.Read(world, w => ConditionUnit(w, id));
                if (unit == null) return DynValue.Nil;
                var t = Combatant(unit.Combatant);t.Set("id", DynValue.NewString(unit.Id));t.Set("owner", DynValue.NewString(unit.Owner));
                trace?.Guard(t, DynValue.NewString("has_tag"), t.Get("has_tag"));
                t.Set("commander", unit.CommanderId == null ? DynValue.Nil : DynValue.NewString(unit.CommanderId));
                t.Set("morale", DynValue.NewNumber(unit.Morale.Effective)); t.Set("movement", DynValue.NewNumber(unit.RemainingMovement));
                t.Set("acted", DynValue.NewBoolean(unit.Acted)); t.Set("objective", DynValue.NewBoolean(unit.Objective));
                t.Set("transport", DynValue.NewBoolean(unit.Transport)); t.Set("experience", DynValue.NewNumber(unit.Experience));
                t.Set("burning", DynValue.NewNumber(unit.Burning));
                t.Set("cell", DynValue.NewNumber(unit.Cell));t.Set("camp", DynValue.NewString(FindFaction(world, unit.Owner)!.Camp));return DynValue.NewTable(t);
            }));
            ctx.Set("faction", DynValue.NewCallback((_, args) =>
            {
                string id = args[args.Count - 1].String;var f = FindFaction(world, id);
                object? Read(WorldState w) => FindFaction(w, id) is { } value
                    ? (value.Id, value.Camp, value.Defeated, value.Human, value.Resources.Money, value.Resources.Industry, value.Resources.Food) : null;
                trace?.Read(world, Read);
                if (f == null) return DynValue.Nil;
                var t = new Table(script);t.Set("id", DynValue.NewString(f.Id));t.Set("camp", DynValue.NewString(f.Camp));
                t.Set("defeated", DynValue.NewBoolean(f.Defeated));t.Set("human", DynValue.NewBoolean(f.Human));
                t.Set("money", DynValue.NewNumber(f.Resources.Money));t.Set("industry", DynValue.NewNumber(f.Resources.Industry));t.Set("food", DynValue.NewNumber(f.Resources.Food));return DynValue.NewTable(t);
            }));
        }
        var state = new Table(script);
        bool lazyState = trace is { FullState: false } && context.World != null;
        if (!lazyState) foreach (var pair in context.State) state.Set(pair.Key, DynValue.NewNumber(pair.Value));
        Table? trackedState = null;
        if (trace is { FullState: false } && context.World is { } conditionWorld)
        {
            var written = new HashSet<string>(StringComparer.Ordinal);
            trackedState = new Table(script);
            var meta = new Table(script);
            meta.Set("__index", DynValue.NewCallback((_, args) =>
            {
                var key = args[args.Count - 1];
                if (key.Type == DataType.String && !written.Contains(key.String))
                {
                    trace.ReadState(conditionWorld, key.String);
                    return context.State.TryGetValue(key.String, out long value) ? DynValue.NewNumber(value) : DynValue.Nil;
                }
                return state.Get(key);
            }));
            meta.Set("__newindex", DynValue.NewCallback((_, args) => {
                var key = args[args.Count - 2];
                if (key.Type == DataType.String) written.Add(key.String);
                state.Set(key, args[args.Count - 1]); return DynValue.Nil; }));
            meta.Set("__len", DynValue.NewCallback((_, _) => { trace.RequireFullState(); return DynValue.Nil; }));
            trackedState.MetaTable = meta;
        }
        ctx.Set("state", DynValue.NewTable(trackedState ?? state));
        ctx.Set("random", DynValue.NewCallback((_, args) =>
        {
            double n = args[args.Count - 1].Number;
            if (!double.IsFinite(n) || n < 1 || n > int.MaxValue || n != Math.Truncate(n))
                throw new ScriptRuntimeException("random(bound) requires a positive integer");
            return DynValue.NewNumber(random.Next((int)n));
        }));
        Table? trackedContext = null;
        if (trace is { FullState: false } && context.World is { } contextWorld)
        {
            // The active country is a dependency only when the script reads it.
            // Keep all writes in the backing table, including deletion: a later
            // lookup must not resurrect a field removed by the script.
            trackedContext = new Table(script);
            var meta = new Table(script);
            meta.Set("__index", DynValue.NewCallback((_, args) => {
                var key = args[args.Count - 1];
                if (key.Type == DataType.String && key.String == "activeFaction")
                    trace.Read(contextWorld, w => w.ActiveFaction);
                if (key.Type == DataType.String && key.String == "round")
                    trace.Read(contextWorld, w => w.Round);
                if (key.Type == DataType.String && key.String == "phase")
                    trace.Read(contextWorld, w => w.Phase);
                if (key.Type == DataType.String && key.String is "unitIds" or "factionIds" or "commanderIds")
                    trace.ReadIdentities(contextWorld, key.String);
                if (key.Type == DataType.String && lazyFields?.TryGetValue(key.String, out var make) == true)
                {
                    ctx.Set(key, make()); lazyFields.Remove(key.String);
                    RuleMetrics.Count("lua.contextIdentityTablesCreated");
                }
                return ctx.Get(key);
            }));
            meta.Set("__newindex", DynValue.NewCallback((_, args) => {
                var key = args[args.Count - 2];
                if (key.Type == DataType.String) lazyFields?.Remove(key.String);
                ctx.Set(args[args.Count - 2], args[args.Count - 1]); return DynValue.Nil;
            }));
            meta.Set("__len", DynValue.NewCallback((_, _) => { trace.RequireFullState(); return DynValue.Nil; }));
            trackedContext.MetaTable = meta;
        }
        else if (trace != null && context.World is { } plainWorld)
        {
            trace.Read(plainWorld, w => w.ActiveFaction);
            // Native observers see the whole original table, including these
            // scalars even if no normal __index read was observed.
            trace.Read(plainWorld, w => w.Round);
            trace.Read(plainWorld, w => w.Phase);
            // Raw/pairs/length observers rerun with original plain tables. Their
            // complete initial identity lists remain dependencies in that mode.
            foreach (string name in new[] { "unitIds", "factionIds", "commanderIds" }) trace.ReadIdentities(plainWorld, name);
        }
        if (trace != null)
        {
            if (trackedState != null || trackedContext != null)
            {
                // Native observers (pairs/next/rawget/table.* and so on) must see
                // the original table layout. Stop tracking before they observe
                // it; even pcall swallowing this error triggers a plain rerun.
                foreach (var table in new[] { script.Globals, math, strings, script.Globals.Get("table").Table })
                foreach (var pair in table.Pairs.Where(p => p.Value.Type == DataType.ClrFunction).ToArray())
                {
                    var callback = pair.Value.Callback.ClrCallback;
                    table.Set(pair.Key, DynValue.NewCallback((execution, arguments) => {
                        for (int i = 0; i < arguments.Count; i++)
                            if (arguments[i].Type == DataType.Table && (ReferenceEquals(arguments[i].Table, trackedState)
                                || ReferenceEquals(arguments[i].Table, trackedContext)))
                                trace.RequireFullState();
                        return callback(execution, arguments);
                    }, pair.Value.Callback.Name));
                }
            }
            foreach (var pair in ctx.Pairs.Where(pair => pair.Value.Type == DataType.ClrFunction).ToArray())
            {
                // These pure snapshot readers record every value they expose.
                // Other callbacks (including random and unit.has_tag) retain the
                // conservative no-reuse behavior.
                if (pair.Key.String is "cell" or "faction" or "commander" or "unit" or "relation"
                    or "event_count" or "unit_destroyed" or "commander_dead") continue;
                trace.Guard(ctx, pair.Key, pair.Value);
            }
            foreach (string name in new[] { "tostring", "print", "error", "pcall", "xpcall", "collectgarbage" })
            {
                var key = DynValue.NewString(name);
                trace.Guard(script.Globals, key, script.Globals.Get(key));
            }
        }
        contextDiagnostic?.Dispose();
        try
        {
            // Source initialization and handler execution share a deterministic instruction budget.
            int budget = 200_000;
            DynValue Bounded(DynValue callable, params DynValue[] args)
            {
                var coroutine = script.CreateCoroutine(callable).Coroutine;
                coroutine.AutoYieldCounter = 1000;
                DynValue result;
                do
                {
                    if ((budget -= 1000) < 0) throw new RuleViolation("extension.lua_budget", file + ": instruction budget exceeded");
                    result = coroutine.Resume(args); args = [];
                } while (coroutine.State != CoroutineState.Dead);
                return result;
            }
            // Share compiled instructions only. Each call still initializes fresh
            // globals, closures and callbacks under the original instruction limit.
            using var code = new MemoryStream(chunk, writable: false);
            DynValue entry;
            using (RuleMetrics.Measure("lua.load")) entry = script.LoadStream(code, null, file);
            using (RuleMetrics.Measure("lua.initialize")) Bounded(entry);
            var handler = script.Globals.Get(function);
            if (handler.Type != DataType.Function) throw new RuleViolation("extension.lua_function", file + ": " + function);
            if (validateOnly) return new(0);
            DynValue answer;
            using (RuleMetrics.Measure("lua.run")) answer = Bounded(handler, DynValue.NewTable(trackedContext ?? ctx));
            if (trace?.RetryWithFullState == true)
                throw new RuleViolation("extension.lua_tracking", "Condition requires the plain state table");
            if (answer.Type == DataType.Table && ReferenceEquals(answer.Table, trackedContext)) trace!.RequireFullState();
            var value = answer.Type == DataType.Table ? answer.Table.Get("value") : answer;
            if (value.Type == DataType.Boolean) value = DynValue.NewNumber(value.Boolean ? 1 : 0);
            if (value.Type != DataType.Number || !double.IsFinite(value.Number)) throw new RuleViolation("extension.lua_result", file + ": return a number or {value=number,state=table}");
            var saved = answer.Type == DataType.Table ? answer.Table.Get("state") : DynValue.Nil;
            if (saved.Type == DataType.Table && (ReferenceEquals(saved.Table, trackedState)
                || ReferenceEquals(saved.Table, trackedContext)))
                trace!.RequireFullState();
            Dictionary<string, long>? counters = null;
            if (!saved.IsNil())
            {
                if (saved.Type != DataType.Table) throw new RuleViolation("extension.lua_state", "Script state must be a table");
                counters = new(StringComparer.Ordinal);
                foreach (var pair in saved.Table.Pairs)
                {
                    if (counters.Count >= 128 || pair.Key.Type != DataType.String || pair.Value.Type != DataType.Number
                        || !double.IsFinite(pair.Value.Number) || Math.Abs(pair.Value.Number) > 9_007_199_254_740_991d || Math.Truncate(pair.Value.Number) != pair.Value.Number)
                        throw new RuleViolation("extension.lua_state", "State requires at most 128 integer values with string keys");
                    counters.Add(pair.Key.String, checked((long)pair.Value.Number));
                }
            }
            return new(value.Number, counters);
        }
        catch (InterpreterException e) { throw new RuleViolation("extension.lua_runtime", file + ": " + e.DecoratedMessage); }
    }
}
