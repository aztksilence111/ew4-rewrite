using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

// Only this type's private array is shared by engine snapshots. Caller-owned
// arrays and read-only wrappers enter through Copy and are detached once.
internal sealed class FrozenValues<T> : IReadOnlyList<T>
{
    private readonly T[] values;
    private FrozenValues(T[] values) => this.values = values;
    private static readonly FrozenValues<T> empty = new(System.Array.Empty<T>());
    internal static FrozenValues<T> Copy(IEnumerable<T> source) => source is FrozenValues<T> frozen ? frozen
        : source is IReadOnlyCollection<T> { Count: 0 } ? empty : new(source.ToArray());
    public int Count => values.Length;
    public T this[int index] => values[index];
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)values).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
