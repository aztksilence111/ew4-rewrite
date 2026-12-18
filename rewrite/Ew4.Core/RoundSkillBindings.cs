using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Ew4.Core;

// Binding identity excludes health/morale/action fields. All referenced lists
// belong to the host's immutable unit snapshots; query outputs are read-only.
internal sealed class RoundSkillBindings
{
    private readonly record struct Key(RuleEventBus Bus, object ProfileSlots, object Traits, object Slots, object Skills, object Statuses);
    private sealed class Identity : IEqualityComparer<Key>
    {
        internal static readonly Identity Instance = new();
        public bool Equals(Key a, Key b) => ReferenceEquals(a.Bus, b.Bus) && ReferenceEquals(a.ProfileSlots, b.ProfileSlots)
            && ReferenceEquals(a.Traits, b.Traits) && ReferenceEquals(a.Slots, b.Slots) && ReferenceEquals(a.Skills, b.Skills) && ReferenceEquals(a.Statuses, b.Statuses);
        public int GetHashCode(Key k) => HashCode.Combine(RuntimeHelpers.GetHashCode(k.Bus), RuntimeHelpers.GetHashCode(k.ProfileSlots),
            RuntimeHelpers.GetHashCode(k.Traits), RuntimeHelpers.GetHashCode(k.Slots), RuntimeHelpers.GetHashCode(k.Skills), RuntimeHelpers.GetHashCode(k.Statuses));
    }
    private readonly Dictionary<Key, (ExtensionSkill Skill, SkillSlot Slot)[]> entries = new(Identity.Instance);
    private readonly Queue<Key> order = new();
    private readonly object gate = new();
    internal (ExtensionSkill Skill, SkillSlot Slot)[] Get(RuleEventBus bus, Combatant unit)
    {
        var key = new Key(bus, unit.Profile.SkillSlots, unit.Profile.Traits, unit.SkillSlots, unit.Skills, unit.Statuses);
        lock (gate)
        {
            if (entries.TryGetValue(key, out var cached))
            { RuleMetrics.Count("ai.skills.bindingShapeReuse"); return cached; }
            var result = bus.Bound(unit).ToArray();
            entries.Add(key, result); order.Enqueue(key);
            while (entries.Count > 512) entries.Remove(order.Dequeue());
            RuleMetrics.Count("ai.skills.bindingShapePrepared");
            return result;
        }
    }
}
