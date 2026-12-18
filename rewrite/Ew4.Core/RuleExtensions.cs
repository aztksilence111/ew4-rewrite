using System;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

public sealed record SkillSlot(string Id, string InstanceId = "", int Level = 1, int Order = 0, float? X = null, float? Y = null)
{
    public IReadOnlyList<NativeSkillEffect>? NativeEffects { get; init; }
    public static void Validate(IEnumerable<SkillSlot> slots)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var slot in slots)
        {
            if (slot == null || string.IsNullOrWhiteSpace(slot.Id) || string.IsNullOrWhiteSpace(slot.InstanceId) || slot.InstanceId.Length > 64
                || slot.InstanceId.Contains('/') || slot.Level < 1 || !ids.Add(slot.InstanceId) || slot.X.HasValue != slot.Y.HasValue
                || float.IsNaN(slot.X ?? 0) || float.IsInfinity(slot.X ?? 0) || float.IsNaN(slot.Y ?? 0) || float.IsInfinity(slot.Y ?? 0))
                throw new RuleViolation("extension.slot", "Invalid or duplicate skill instance");
            if (slot.NativeEffects != null) NativeSkillComposition.Validate(slot.NativeEffects);
        }
    }
}
public sealed record ExtensionEffect
{
    public string Event { get; init; } = "combat.modify_damage";
    public string Operation { get; init; } = "damage_multiplier";
    public double Value { get; init; } = 1;
    public string? TargetTag { get; init; }
    public string? Script { get; init; }
    public string? Function { get; init; }
    public string Scope { get; init; } = "target";
    public int Radius { get; init; }
    public string Relation { get; init; } = "any";
    public string? Profile { get; init; }
    public string? Status { get; init; }
    public int Duration { get; init; }
    public ExtensionEffectCondition? When { get; init; }
}
public sealed record ExtensionSkill
{
    public SkillPreset? Preset { get; init; }
    public IReadOnlyList<SkillPreset> Presets { get; init; } = Array.Empty<SkillPreset>();
    public string Id { get; init; } = "";
    public string NameKey { get; init; } = "";
    public string DescriptionKey { get; init; } = "";
    public string? Icon { get; init; }
    public string Kind { get; init; } = "passive";
    public string Target { get; init; } = "self";
    public int Range { get; init; } = 1;
    public int Cooldown { get; init; }
    public bool EndsAction { get; init; } = true;
    public Resources Cost { get; init; } = new(0, 0, 0);
    public ManeuverRule? Maneuver { get; init; }
    public TerritoryAuraRule? TerritoryAura { get; init; }
    public RecoveryNetworkRule? RecoveryNetwork { get; init; }
    public CommandOrder? Order { get; init; }
    public string[] NativeSkills { get; init; } = Array.Empty<string>();
    public IReadOnlyList<NativeSkillEffect> NativeEffects { get; init; } = Array.Empty<NativeSkillEffect>();
    public IReadOnlyList<ExtensionEffect> Effects { get; init; } = Array.Empty<ExtensionEffect>();
}
public sealed record RuleUnitLocation(int Cell, string Terrain, string? Building, int BuildingLevel, string? Installation);
public sealed record RuleScriptContext(string Event, Combatant? Source, Combatant? Target, int Level,
    int Round, double Value, IReadOnlyDictionary<string, long> State, WorldState? World = null, string? PlayerCamp = null,
    string? SourceId = null, string? TargetId = null, int? TargetCell = null, int Stacks = 1, int RemainingTurns = 0,
    string? SkillId = null, string? InstanceId = null, string? ItemId = null, int? Distance = null,
    string? SourceType = null, string? TargetType = null);
public sealed record RuleScriptResult(double Value, IReadOnlyDictionary<string, long>? State = null);
public interface IRuleScriptRuntime
{
    RuleScriptResult Run(string file, string function, RuleScriptContext context, Ew4Random random);

    // Engine-owned adapters may consume immutable cell snapshots. An arbitrary
    // callback keeps the original array-copy contract; Mod configuration cannot opt in.
    internal bool SupportsImmutableWorldCells => false;

    // Only engine adapters that expose detached script tables can retain read
    // indexes during a synchronous query. This grants no validation proof.
    internal bool SupportsPlanningQueries => false;

    internal IDisposable? BeginScenarioConditionBatch() => null;

    internal bool TestScenarioCondition(string file, string function, long value, WorldState world, string playerCamp) =>
        Run(file, function, new("scenario.condition", null, null, 1, world.Round, value, world.ExtensionState, world, playerCamp),
            new Ew4Random(world.RandomState)).Value != 0;
}

public sealed partial class RuleEventBus
{
    public IReadOnlyDictionary<string, ExtensionSkill> Skills { get; }
    public IRuleScriptRuntime? Scripts { get; }
    public IReadOnlyDictionary<string, ExtensionStatus> Statuses { get; }
    public bool TacticalEnabled { get; }
    public bool OrdersEnabled { get; }
    internal int MaximumCombatOrderRadius
    {
        get
        {
            int radius = 0;
            foreach (var skill in Skills.Values)
                if (skill.Order is { } order)
                {
                    if (order.Event == "combat") radius = Math.Max(radius, order.Recipients.Radius);
                    foreach (var additional in order.Additional)
                        if (additional.Event == "combat") radius = Math.Max(radius, additional.Recipients.Radius);
                }
            return radius;
        }
    }
    internal bool HasPassiveAiManeuvers { get; }
    public bool NativeCompositionEnabled { get; }
    public bool PresetsEnabled { get; }
    public bool PresetAurasEnabled { get; }
    public bool PresetRangeEnabled { get; }
    public bool PresetContinuationEnabled { get; }
    public bool PresetCrossFactionEnabled { get; }
    public int PresetMaximumRadius { get; }
    public int PresetRangeCeiling { get; }
    public RuleEventBus(IReadOnlyDictionary<string, ExtensionSkill> skills, IRuleScriptRuntime? scripts = null,
        IReadOnlyDictionary<string, ExtensionStatus>? statuses = null)
    { Skills = skills; Scripts = scripts; Statuses = statuses ?? new Dictionary<string, ExtensionStatus>();
        TacticalEnabled = skills.Values.Any(s => s.Maneuver != null || s.TerritoryAura != null || s.RecoveryNetwork != null);
        NativeCompositionEnabled = skills.Values.Any(s => s.NativeEffects.Count > 0);
        PresetsEnabled = skills.Values.Any(s => s.Preset != null || s.Presets.Count > 0);
        PresetRangeEnabled = skills.Values.SelectMany(SkillPresets.Components).Any(p => p.Type == "range_support");
        PresetContinuationEnabled = skills.Values.SelectMany(SkillPresets.Components).Any(p => p.Type is "extra_action" or "kill_continuation");
        PresetCrossFactionEnabled = skills.Values.SelectMany(SkillPresets.Components).Any(p => p.Recipients is { } r && (r.Allied || !r.Own));
        PresetMaximumRadius = skills.Values.SelectMany(SkillPresets.Components).Select(p => p.Recipients?.Radius ?? 0).DefaultIfEmpty().Max();
        PresetRangeCeiling = skills.Values.Sum(s => SkillPresets.Components(s).Where(p => p.Type == "range_support")
            .Select(p => p.Bonus?.Range ?? 0).DefaultIfEmpty().Max());
        PresetAurasEnabled = skills.Values.SelectMany(SkillPresets.Components).Any(p => p.EquipmentEffects is { } e
            && (e.AdjacentAttack > 0 || e.AdjacentDefense > 0 || e.AdjacentHealing > 0));
        OrdersEnabled = skills.Values.Any(s => s.Order != null);
        HasPassiveAiManeuvers = skills.Values.Any(s => s.Kind != "active" && s.Maneuver != null); }

    public static IReadOnlyList<SkillSlot> Slots(Combatant unit) => unit.Profile.SkillSlots.Concat(unit.SkillSlots.Count > 0
        ? unit.SkillSlots : unit.Skills.Select((id, i) => new SkillSlot(id, "legacy." + i))).ToArray();

    public IEnumerable<(ExtensionSkill Skill, SkillSlot Slot)> Bound(Combatant unit) => Slots(unit)
        .Concat(unit.Profile.Traits.Select(id => new SkillSlot(id, "trait." + id)))
        .Where(s => Skills.ContainsKey(s.Id)).Select(s => (Skills[s.Id], s)).Concat(StatusBindings(unit));

    // Unrelated scripts must not invalidate a pure movement query. A bound Lua
    // movement modifier stays on the full path, including every invocation.
    internal bool HasScriptedMovementBudget(Combatant unit) => (RoundPlanningContext.Current?.Bound(this, unit) ?? Bound(unit))
        .Any(p => p.Skill.Kind == "passive" && p.Skill.Effects.Any(e => e.Event == "movement.modify" && e.Script != null));

    private static string? ItemId(SkillSlot slot)
    {
        if (!slot.InstanceId.StartsWith("item.", StringComparison.Ordinal)) return null;
        int end = slot.InstanceId.IndexOf('.', 5);
        return end > 5 ? "ew4.item." + slot.InstanceId.Substring(5, end - 5) : null;
    }

    internal static bool TypeDamageEffect(ExtensionEffect effect) => effect.Event == "combat.modify_damage"
        ? effect.When?.TargetCategories.Count > 0 : effect.Event == "combat.modify_incoming_damage" && effect.When?.SourceCategories.Count > 0;

    internal bool HasTypeDamage(string ev, Combatant source, Combatant target, string type, int? distance) =>
        Bound(source).Where(p => p.Skill.Kind == "passive").SelectMany(p => p.Skill.Effects)
            .Any(e => e.Event == ev && TypeDamageEffect(e) && (e.TargetTag == null || target.Profile.Traits.Contains(e.TargetTag))
                && e.When!.Matches(source, target, distance, sourceType: ev == "combat.modify_incoming_damage" ? type : null,
                    targetType: ev == "combat.modify_damage" ? type : null));

    public double Modify(string ev, string operation, double value, Combatant source, Combatant target, Ew4Random random, int? distance = null)
        => ModifyFiltered(ev, operation, value, source, target, random, distance);

    internal double ModifyFiltered(string ev, string operation, double value, Combatant source, Combatant target, Ew4Random random,
        int? distance, bool? typedOnly = null, string? sourceType = null, string? targetType = null)
    {
        foreach (var (skill, slot) in Bound(source).Where(p => p.Skill.Kind == "passive"))
            foreach (var effect in skill.Effects.Where(e => e.Event == ev && e.Operation == operation
                && (e.TargetTag == null || target.Profile.Traits.Contains(e.TargetTag))
                && (!typedOnly.HasValue || TypeDamageEffect(e) == typedOnly.Value)
                && (e.When == null || e.When.Matches(source, target, distance, sourceType: sourceType, targetType: targetType))))
            {
                var status = source.Statuses.SingleOrDefault(s => "status." + s.Id == slot.InstanceId);
                double amount = effect.Script == null ? StackedValue(effect, status) : Scripts!.Run(effect.Script, effect.Function!,
                    new(ev, source, target, slot.Level, 0, value, new Dictionary<string, long>(),
                        Stacks: status?.Stacks ?? 1, RemainingTurns: status?.RemainingTurns ?? 0,
                        SkillId: skill.Id, InstanceId: slot.InstanceId, ItemId: ItemId(slot), Distance: distance,
                        SourceType: sourceType, TargetType: targetType), random).Value;
                value = operation.EndsWith("multiplier", StringComparison.Ordinal) ? value * amount
                    : operation == "counterattack" ? Math.Min(value, amount) : value + amount;
                if (double.IsNaN(value) || double.IsInfinity(value) || value < 0 || value > int.MaxValue)
                    throw new RuleViolation("extension.value", "Invalid rule result: " + skill.Id);
            }
        return value;
    }

    public WorldState DispatchFactionTurn(WorldState world, string faction, string ev)
    {
        using var timing = RuleMetrics.Measure("extension.factionDispatch");
        var ids = FrozenWorldUnits.OwnedBy(world.Units, faction).Select(u => u.Id).ToArray();
        RuleMetrics.Count("execution.dispatch.ownerCandidates", ids.Length);
        foreach (string id in ids)
        {
            var unit = world.Units is FrozenWorldUnits ? FrozenWorldUnits.Find(world.Units, id) : world.Units.SingleOrDefault(u => u.Id == id);
            if (unit == null || !(PlanningScope.Queries(world) != null ? RoundPlanningContext.Current?.Bound(this, unit.Combatant) ?? Bound(unit.Combatant) : Bound(unit.Combatant))
                .Any(p => p.Skill.Kind == "passive" && p.Skill.Effects.Any(e => e.Event == ev))) continue;
            world = Dispatch(world, ev, id, new Ew4Random(world.RandomState));
        }
        return world;
    }

    public WorldState Dispatch(WorldState world, string ev, string unitId, Ew4Random random, string? onlyInstance = null, string? targetId = null,
        UnitState? eventSource = null, int? targetCell = null, WorldMoveRules? movement = null, SkillSlot? grantedSlot = null)
    {
        using var timing = RuleMetrics.Measure("extension.dispatch");
        UnitState? Find(string id) => world.Units is FrozenWorldUnits ? FrozenWorldUnits.Find(world.Units, id) : world.Units.SingleOrDefault(u => u.Id == id);
        var source = Find(unitId) ?? eventSource;
        if (source == null) return world;
        var target = targetId == null ? source : Find(targetId) ?? throw new InvalidOperationException("Sequence contains no matching element");
        var bindings = grantedSlot == null ? Bound(source.Combatant).Where(p => onlyInstance != null
            ? p.Slot.InstanceId == onlyInstance : p.Skill.Kind == "passive")
            : new[] { (Skill: Skills[grantedSlot.Id], Slot: grantedSlot) };
        foreach (var (skill, slot) in bindings)
            foreach (var effect in skill.Effects.Where(e => e.Event == ev))
            {
                if (ev == "skill.activate" && !world.Units.Any(u => u.Id == unitId))
                    return world.RandomState == random.State ? world : world with { RandomState = random.State };
                var status = source.Combatant.Statuses.SingleOrDefault(s => "status." + s.Id == slot.InstanceId);
                foreach (var affected in EffectTargets(world, source, target, targetCell, effect))
                {
                    var currentSource = Find(source.Id) ?? source;
                    RuleUnitLocation Location(int cell) => new(cell, world.Cells[cell].DefenseTerrain,
                        world.Cells[cell].BuildingKind, world.Cells[cell].BuildingLevel, world.Cells[cell].InstallationKind);
                    Combatant Located(UnitState unit) => unit.Combatant with { RuleLocation = Location(unit.Cell) };
                    if (effect.When != null && !effect.When.Matches(Located(currentSource), affected == null ? null : Located(affected),
                        new HexMap(world.Width, world.Height).Distance(currentSource.Cell, affected?.Cell ?? targetCell ?? target.Cell),
                        affected == null ? Location(targetCell ?? target.Cell) : null)) continue;
                    string prefix = unitId + "/" + slot.InstanceId + "/";
                    // Static effects never read a script-local table. Script inputs
                    // remain detached, and a state container is copied only on write.
                    var local = effect.Script == null ? null : world.ExtensionState
                        .Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal))
                        .ToDictionary(p => p.Key[prefix.Length..], p => p.Value, StringComparer.Ordinal);
                    if (local != null) RuleMetrics.Count("extension.dispatch.localStateReads", world.ExtensionState.Count);
                    else RuleMetrics.Count("extension.dispatch.staticStateCopiesAvoided");
                    var result = effect.Script == null ? new RuleScriptResult(StackedValue(effect, status)) : Scripts!.Run(effect.Script, effect.Function!,
                        new(ev, currentSource.Combatant, affected?.Combatant, slot.Level, world.Round, effect.Value, local!, world,
                            SourceId: source.Id, TargetId: affected?.Id, TargetCell: targetCell ?? target.Cell,
                            Stacks: status?.Stacks ?? 1, RemainingTurns: status?.RemainingTurns ?? 0,
                            SkillId: skill.Id, InstanceId: slot.InstanceId, ItemId: ItemId(slot)), random);
                    if (result.State != null) foreach (var pair in result.State)
                    {
                        if (string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length > 64 || pair.Key.Contains('/'))
                            throw new RuleViolation("extension.state", "Invalid script state key");
                    }
                    if (double.IsNaN(result.Value) || double.IsInfinity(result.Value) || result.Value < (effect.Operation is "movement" or "morale" ? int.MinValue : 0) || result.Value > int.MaxValue)
                        throw new RuleViolation("extension.value", "Invalid event result: " + skill.Id);
                    if (effect.Operation == "summon" && result.Value != 1)
                        throw new RuleViolation("skill.summon", "A summon effect must return exactly one unit");
                    if (effect.Operation == "morale" && (result.Value != Math.Truncate(result.Value) || result.Value is < -3 or > 1))
                        throw new RuleViolation("skill.morale", "Morale must be an integer between -3 and 1");
                    int amount = checked((int)result.Value);
                    if (result.State is { Count: > 0 })
                    {
                        var writes = result.State.Select(pair => (Key: prefix + pair.Key, Value: pair.Value)).ToArray();
                        bool changed = writes.Any(pair => !world.ExtensionState.TryGetValue(pair.Key, out long old) || old != pair.Value);
                        if (changed) RuleMetrics.Count("extension.dispatch.copiedStateEntries", world.ExtensionState.Count);
                        if (effect.Script == null || Scripts?.SupportsPlanningQueries == true)
                            world = PlanningScope.WithExtensionValues(world, writes);
                        else
                        {
                            // Arbitrary adapters retain the old detached-state and
                            // conservative provenance contract even for equal values.
                            var counters = world.ExtensionState.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                            foreach (var pair in writes) counters[pair.Key] = pair.Value;
                            world = world with { ExtensionState = counters };
                        }
                    }
                    else if (effect.Script != null && Scripts?.SupportsPlanningQueries != true)
                        world = world with { ExtensionState = world.ExtensionState.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal) };
                    if (world.RandomState != random.State)
                    {
                        var prior = world;
                        world = world with { RandomState = random.State };
                        if (effect.Script == null || Scripts?.SupportsPlanningQueries == true)
                            RoundPlanningContext.Current?.Writes.Alias(prior, world);
                    }
                    world = ApplyEffect(world, currentSource, affected, targetCell ?? target.Cell, effect, amount, slot.Level,
                        status, movement);
                    random.Commit(world.RandomState);
                }
            }
        return world.RandomState == random.State ? world : world with { RandomState = random.State };
    }
}

public static class WorldSkillActions
{
    public static WorldChange Execute(WorldState state, long revision, string unitId, string instanceId, string? targetId,
        RuleEventBus bus, WorldMoveRules movement, int? targetCell = null, IReadOnlyList<string>? targets = null, string? secondaryTarget = null, WorldBattleRules? battle = null)
    {
        state.Validate();
        var unit = state.Units.SingleOrDefault(u => u.Id == unitId);
        if (state.Revision != revision || state.Phase != TurnPhase.Active || state.PendingDialogue != null
            || unit == null || unit.Owner != state.ActiveFaction || unit.Morale.Effective == -3)
            throw new RuleViolation("skill.unavailable", "Unit cannot use a skill now");
        var binding = bus.Bound(unit.Combatant).SingleOrDefault(p => p.Slot.InstanceId == instanceId);
        var skill = binding.Skill ?? throw new RuleViolation("skill.unknown", "Unknown skill instance");
        bool pendingOrder = skill.Order != null && CommandOrders.HasPending(state, unit, skill);
        if (unit.Acted && skill.Order == null) throw new RuleViolation("skill.unavailable", "Unit has already acted");
        if (skill.Maneuver == null && skill.Order == null && targets != null) throw new RuleViolation("skill.target", "This skill does not accept multiple targets");
        var target = targetId == null || skill.Order!=null && targetId.StartsWith("cell.",StringComparison.Ordinal)
            ? unit : state.Units.SingleOrDefault(u => u.Id == targetId);
        string key = TacticalSkills.CooldownKey(unit, skill, instanceId);
        if (skill.Kind != "active" && !pendingOrder || target == null || !pendingOrder && state.ExtensionState.TryGetValue(key, out long ready) && ready > state.Round)
            throw new RuleViolation("skill.unavailable", "Skill unavailable or cooling down");
        if (skill.Target == "cell" && (targetId != null || targetCell == null || !bus.ValidCellTarget(state, unit, skill, targetCell.Value))
            || skill.Target != "cell" && targetCell != null)
            throw new RuleViolation("skill.target", "Invalid skill cell target");
        bool allied = WorldDiplomacy.Allied(state, unit.Owner, target.Owner);
        bool hostile = !allied;
        if (skill.Order == null && (skill.Target == "self" && target.Id != unit.Id || skill.Target == "ally" && !allied || skill.Target == "enemy" && !hostile
            || new HexMap(state.Width, state.Height).Distance(unit.Cell, targetCell ?? target.Cell) > skill.Range))
            throw new RuleViolation("skill.target", "Invalid skill target");
        var faction = state.Factions.Single(f => f.Id == unit.Owner);
        if (skill.Cost.Money > 0 && faction.Resources.Money < skill.Cost.Money || skill.Cost.Industry > 0 && faction.Resources.Industry < skill.Cost.Industry
            || skill.Cost.Food > 0 && faction.Resources.Food < skill.Cost.Food)
            throw new RuleViolation("skill.resources", "Insufficient resources");
        if (state.PendingOrderAction != null) throw new RuleViolation("orders.reaction", "Resolve the pending reaction first");
        if (!state.OrderProbe && state.OrderChoices.Count == 0 && CommandOrders.NeedsReactionProbe(bus, state))
        {
            var probe = Execute(state with { OrderProbe = true }, revision, unitId, instanceId, targetId, bus, movement, targetCell, targets, secondaryTarget,battle).State;
            var queued = CommandOrders.QueueProbedAction(state, probe, new("skill", unitId, targetId, instanceId, targets?.ToArray(), secondaryTarget, TargetCell: targetCell));
            if (queued.PendingOrderAction != null) return new(queued, new[] { new WorldNotice("orders.reaction", unitId) });
        }
        var next = state.Copy() with { Factions = state.Factions.Select(f => f.Id != unit.Owner ? f : f with { Resources = new(
            checked(f.Resources.Money - skill.Cost.Money), checked(f.Resources.Industry - skill.Cost.Industry), checked(f.Resources.Food - skill.Cost.Food)) }).ToArray() };
        if (skill.Effects.Any(e => e.Operation == "damage") && target.Owner != unit.Owner)
            next = WorldDiplomacy.Attacked(next, unit.Owner, target.Owner, movement.NeutralCamps);
        next = skill.Order != null ? CommandOrders.Activate(next, unit, skill, binding.Slot, targets, targetId, bus, secondaryTarget)
            : skill.Maneuver != null ? TacticalSkills.Activate(next, unit, skill, binding.Slot, targets, bus)
            : bus.Dispatch(next, "skill.activate", unitId, new Ew4Random(state.RandomState), instanceId,
                skill.Target == "cell" ? null : target.Id, targetCell: targetCell, movement: movement);
        next=CommandOrders.ExecuteStrike(next,unit,skill,targetId,battle);
        if (next.Units.SingleOrDefault(u => u.Id == unitId) is UnitState relocated && relocated.Cell != unit.Cell)
            next = bus.Dispatch(next, "unit.move_end", unitId, new Ew4Random(next.RandomState));
        var counters = next.ExtensionState.ToDictionary(p => p.Key, p => p.Value);
        if (!pendingOrder) counters[key] = checked(state.Round + Math.Max(1, skill.Cooldown));
        next = next with { ExtensionState = counters, Revision = checked(revision + 1), Units = next.Units.Select(u => u.Id == unitId && skill.EndsAction
            ? u with { Acted = true, RemainingMovement = 0 } : u).ToArray() };
        var events = ScenarioRules.Evaluate(next, bus.Scripts);
        next = events.State;
        if (movement.PlayerCamp != null && next.Outcome == BattleOutcome.Continue && next.PendingDialogue == null)
        {
            next = WorldVictory.Resolve(next, movement.PlayerCamp, movement.Victory, movement.NeutralCamps);
        }
        next.Validate();
        var notices = new List<WorldNotice> { new("skill.used", unitId) };
        notices.AddRange(RuleEventBus.ChangeNotices(state, next));
        notices.AddRange(events.Notices);
        return new(next, notices);
    }
}
