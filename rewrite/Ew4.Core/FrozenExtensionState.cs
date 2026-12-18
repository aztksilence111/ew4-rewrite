using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Ew4.Core;

// Host-owned counter snapshots. Enumeration keeps insertion order for scripts
// and save bytes; a value update replaces only its private 64-entry page.
internal sealed class FrozenExtensionState : IReadOnlyDictionary<string, long>
{
    private const int PageSize = 64;
    private const int BucketCount = 64;
    private readonly Dictionary<string, int>?[] slots;
    private readonly KeyValuePair<string, long>[][] pages;
    internal bool ValidKeys { get; }
    public int Count { get; }
    private static int Bucket(string key) => StringComparer.Ordinal.GetHashCode(key) & (BucketCount - 1);
    private FrozenExtensionState(Dictionary<string, int>?[] index, KeyValuePair<string, long>[][] values, bool validKeys, int count)
    { slots = index; pages = values; ValidKeys = validKeys; Count = count; }
    private static FrozenExtensionState Copy(IReadOnlyDictionary<string, long> source)
    {
        var index = new Dictionary<string, int>?[BucketCount];
        var values = new KeyValuePair<string, long>[(source.Count + PageSize - 1) / PageSize][];
        int i = 0;
        bool validKeys = true;
        foreach (var pair in source)
        {
            if (i % PageSize == 0) values[i / PageSize] = new KeyValuePair<string, long>[PageSize];
            (index[Bucket(pair.Key)] ??= new(StringComparer.Ordinal)).Add(pair.Key, i);
            validKeys &= !string.IsNullOrWhiteSpace(pair.Key) && pair.Key.Length <= 512;
            values[i / PageSize][i % PageSize] = pair; i++;
        }
        return new(index, values, validKeys, i);
    }
    internal static IReadOnlyDictionary<string, long> Update(IReadOnlyDictionary<string, long> source,
        IReadOnlyList<(string Key, long Value)> changes)
    {
        if (changes.All(pair => source.TryGetValue(pair.Key, out long value) && value == pair.Value)) return source;
        var prior = source as FrozenExtensionState ?? Copy(source);
        var index = prior.slots;
        var changedBuckets = new HashSet<int>();
        int count = prior.Count;
        var values = prior.pages.ToList();
        var changedPages = new HashSet<int>();
        bool changed = false;
        bool validKeys = prior.ValidKeys;
        foreach (var (key, value) in changes)
        {
            int bucket = Bucket(key);
            int slot = -1;
            if (index[bucket] == null || !index[bucket]!.TryGetValue(key, out slot))
            {
                if (ReferenceEquals(index, prior.slots)) index = (Dictionary<string, int>?[])prior.slots.Clone();
                if (changedBuckets.Add(bucket)) index[bucket] = index[bucket] is { } old
                    ? new(old, StringComparer.Ordinal) : new(StringComparer.Ordinal);
                slot = count++; index[bucket]!.Add(key, slot);
                validKeys &= !string.IsNullOrWhiteSpace(key) && key.Length <= 512;
            }
            else if (values[slot / PageSize][slot % PageSize].Value == value) continue;
            int page = slot / PageSize;
            if (page == values.Count)
            { values.Add(new KeyValuePair<string, long>[PageSize]); changedPages.Add(page); }
            else if (changedPages.Add(page)) values[page] = (KeyValuePair<string, long>[])values[page].Clone();
            values[page][slot % PageSize] = new(key, value); changed = true;
        }
        if (!changed) return source;
        RuleMetrics.Count("extension.state.valuePagesCopied", changedPages.Count);
        RuleMetrics.Count("extension.state.indexBucketsCopied", changedBuckets.Count);
        return new FrozenExtensionState(index, values.ToArray(), validKeys, count);
    }
    public long this[string key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException(key);
    public bool ContainsKey(string key) => slots[Bucket(key)]?.ContainsKey(key) == true;
    public bool TryGetValue(string key, out long value)
    {
        var bucket = slots[Bucket(key)];
        if (bucket != null && bucket.TryGetValue(key, out int slot)) { value = pages[slot / PageSize][slot % PageSize].Value; return true; }
        value = default; return false;
    }
    public IEnumerable<string> Keys => this.Select(pair => pair.Key);
    public IEnumerable<long> Values => this.Select(pair => pair.Value);
    public IEnumerator<KeyValuePair<string, long>> GetEnumerator()
    {
        for (int slot = 0; slot < Count; slot++) yield return pages[slot / PageSize][slot % PageSize];
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
