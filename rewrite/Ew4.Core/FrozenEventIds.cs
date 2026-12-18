using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

// Stable serialization order plus constant-time membership. Only owned lists
// are shared; callers' arrays/lists are copied once on entering frozen scopes.
internal sealed class FrozenEventIds : IReadOnlyList<string>, ICollection<string>
{
    private readonly string[] values;
    private readonly HashSet<string> ids;
    private FrozenEventIds(IEnumerable<string> source)
    { values = source.ToArray(); ids = new(values, StringComparer.Ordinal); }
    internal static IReadOnlyList<string> Copy(IReadOnlyList<string> source) => source is FrozenEventIds ? source : new FrozenEventIds(source);
    internal static IReadOnlyList<string> Add(IReadOnlyList<string> source, string id) => new FrozenEventIds(source.Append(id));
    public int Count => values.Length;
    public string this[int index] => values[index];
    public bool Contains(string id) => ids.Contains(id);
    public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)values).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    bool ICollection<string>.IsReadOnly => true;
    void ICollection<string>.CopyTo(string[] array, int index) => values.CopyTo(array, index);
    void ICollection<string>.Add(string value) => throw new NotSupportedException();
    bool ICollection<string>.Remove(string value) => throw new NotSupportedException();
    void ICollection<string>.Clear() => throw new NotSupportedException();
}
