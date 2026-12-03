using Ew4.Core;

namespace Ew4.Client;

// The Android diagnostic bridge enables a collector for one synchronous request.
public sealed class ClientRequestMetrics : IDisposable
{
    private readonly RuleMetrics metrics = RuleMetrics.Begin();
    private ClientRequestMetrics() { }
    public static ClientRequestMetrics Begin() => new();
    public static IDisposable? Measure(string name) => RuleMetrics.Measure(name);
    public IReadOnlyDictionary<string, double> Snapshot() => metrics.Snapshot();
    public IReadOnlyDictionary<string, long> Counts() => metrics.Counts();
    public void Dispose() => metrics.Dispose();
}
