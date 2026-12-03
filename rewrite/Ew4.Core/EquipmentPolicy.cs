namespace Ew4.Core;

public sealed record EquipmentPolicy
{
    public static EquipmentPolicy Default { get; } = new();
    public bool AllowDuplicates { get; init; } = true;
    public int? MaximumCopiesPerCommander { get; init; }
    public void Validate()
    {
        if (MaximumCopiesPerCommander < 1)
            throw new RuleViolation("equipment.policy", "Maximum copies per commander must be positive or null");
    }
    public bool AllowsAnother(int equippedCopies) => equippedCopies < (AllowDuplicates ? MaximumCopiesPerCommander ?? int.MaxValue : 1);
}
