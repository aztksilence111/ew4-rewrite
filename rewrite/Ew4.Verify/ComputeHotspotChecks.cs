using System.Reflection;
using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Persistence;

internal static class ComputeHotspotChecks
{
    internal static int Run(string root)
    {
        int checks = 0;
        void Check(bool value, string label) { checks++; if (!value) throw new InvalidOperationException("Compute encoding: " + label); }
        var profile = WorldChecks.Example().Units[0].Combatant.Profile;
        var writer = typeof(ClientGame).GetMethod("WriteGeneratedSlot", BindingFlags.NonPublic | BindingFlags.Static)!;
        using var tutorial = JsonDocument.Parse("{\"text\":\"中文<&>\\\"session\\\":null\",\"session\":null,\"steps\":[1,2]}");
        foreach (bool populated in new[] { false, true })
        {
            var slot = new ClientSlot("中文<&>", populated ? "fra" : null,
                System.Text.Encoding.UTF8.GetBytes("{\"format\":\"test\",\"payload\":{\"text\":\"中文\"}}"),
                Tutorial: populated ? tutorial.RootElement : null, Round: populated ? 8 : 0,
                SavedAt: populated ? DateTimeOffset.Parse("2026-12-03T12:34:56.789+08:00") : null,
                LocalPlayers: populated ? ["one", "two"] : null, ModName: "中文", SaveIdentity: "identity",
                RuleProfiles: populated ? new Dictionary<string, UnitProfile> { ["profile"] = profile } : null);
            using var stream = new MemoryStream();
            writer.Invoke(null, [stream, slot, (Action<Stream>)(target => target.Write(slot.Session))]);
            Check(stream.ToArray().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(slot, ClientGame.Json)), "slot field order/escaping/nulls " + populated);
        }
        bool rejected = false;
        try { JsonSerializer.SerializeToUtf8Bytes(new ClientSlot("bad", null, [123]), ClientGame.Json); }
        catch (JsonException) { rejected = true; }
        Check(rejected, "general slot converter still validates external JSON");
        byte[] Read(string path) => File.ReadAllBytes(Path.Combine(root, "rewrite/data", path.StartsWith("data/") ? "legacy/" + path[5..] : path));
        var session = new ClientContent(Read, ["conquest1.btl"]).Start("conquest1", "fra").Session;
        byte[] expected = SessionSave.Encode(session);
        var prepared = SessionSave.Prepare(session);
        using var first = new MemoryStream(); prepared.WriteTo(first);
        Check(first.ToArray().SequenceEqual(expected), "prepared output exact bytes/checksums");
        byte[] external = prepared.ToArray(); external[0] ^= 1;
        Check(prepared.ToArray().SequenceEqual(expected), "returned byte array independent");
        using (var nested = SessionSave.Prepare(session))
        {
            Check(nested.ToArray().SequenceEqual(expected), "nested lease keeps outer storage");
            Check(prepared.ToArray().SequenceEqual(expected), "nested encoding cannot overwrite outer");
        }
        try { prepared.WriteTo(new FailingStream()); throw new InvalidOperationException("Expected write failure"); }
        catch (IOException) { checks++; }
        Check(prepared.ToArray().SequenceEqual(expected), "failed write does not corrupt lease");
        prepared.Dispose(); prepared.Dispose();
        bool disposed = false;
        try { prepared.WriteTo(first); } catch (ObjectDisposedException) { disposed = true; }
        Check(disposed, "released pooled storage never exposed");
        var parallel = Enumerable.Range(0, 8).AsParallel().Select(_ => {
            using var own = SessionSave.Prepare(session); return own.ToArray();
        }).ToArray();
        Check(parallel.All(bytes => bytes.SequenceEqual(expected)), "parallel leases isolated");
        using var large = SessionSave.Prepare(session);
        var realSlot = new ClientSlot("conquest1", "fra", expected);
        using var result = new MemoryStream();
        writer.Invoke(null, [result, realSlot, (Action<Stream>)large.WriteTo]);
        Check(result.ToArray().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(realSlot, ClientGame.Json)), "real generated session exact inline slot");
        return checks;
    }
    private sealed class FailingStream : MemoryStream
    {
        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("fixture failure");
    }
}
