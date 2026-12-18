using System;
using System.Runtime.CompilerServices;

namespace Ew4.Core;

// Only engine copy writers publish aliases. A new configuration object is a
// new identity unless its writer certifies a value-preserving detached copy.
// No world hashes, collection comparisons or retained source worlds.
internal static class CopiedConfigurationIdentity
{
    private sealed class Token { }
    private static readonly ConditionalWeakTable<object, Token> tokens = new();
    internal static bool Same(object? first, object? second) => ReferenceEquals(first, second)
        || first != null && second != null && tokens.TryGetValue(first, out var a)
            && tokens.TryGetValue(second, out var b) && ReferenceEquals(a, b);
    internal static void Alias(object? source, object? copy)
    {
        if (source == null || copy == null || ReferenceEquals(source, copy)) return;
        tokens.AddOrUpdate(copy, tokens.GetValue(source, _ => new()));
    }
}
