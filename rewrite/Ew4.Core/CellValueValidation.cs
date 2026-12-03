using System;

namespace Ew4.Core;

// CellState and its children are sealed immutable value records. Own an array of
// the last validated values, never the caller's list. Every position is inspected
// again, so replacing an entry in that same list cannot retain its proof.
internal sealed class CellValueValidation
{
    [ThreadStatic] private static CellValueValidation? previous;
    private readonly CellState?[] values;
    private CellValueValidation(int count) => values = new CellState?[count];
    internal static CellValueValidation For(int count) => previous != null && previous.values.Length == count
        ? previous : previous = new(count);

    internal void Validate(CellState cell, int index)
    {
        if (ReferenceEquals(values[index], cell)) return;
        WorldState.ValidateCellValue(cell);
        values[index] = cell;
    }
}
