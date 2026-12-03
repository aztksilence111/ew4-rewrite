using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using Ew4.Core;

namespace Ew4.Persistence;

// Buffers are local to one encoding operation; returned arrays never back a save.
internal sealed class SaveBuffer : IBufferWriter<byte>, IDisposable
{
    private byte[] buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
    private int length;
    internal ReadOnlySpan<byte> WrittenSpan => buffer.AsSpan(0, length);
    public void Advance(int count)
    {
        if (count < 0 || count > buffer.Length - length) throw new ArgumentOutOfRangeException(nameof(count));
        length += count;
    }
    public Memory<byte> GetMemory(int sizeHint = 0) { Ensure(sizeHint); return buffer.AsMemory(length); }
    public Span<byte> GetSpan(int sizeHint = 0) { Ensure(sizeHint); return buffer.AsSpan(length); }
    private void Ensure(int sizeHint)
    {
        if (sizeHint < 0) throw new ArgumentOutOfRangeException(nameof(sizeHint));
        int needed = checked(length + Math.Max(1, sizeHint));
        if (needed <= buffer.Length) return;
        var next = ArrayPool<byte>.Shared.Rent(Math.Max(needed, checked(buffer.Length * 2)));
        buffer.AsSpan(0, length).CopyTo(next);
        RuleMetrics.Count("save.buffer.growthCopiedBytes", length);
        ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        buffer = next;
    }
    // Reserve the checksum in the same owned buffer as its payload. Offsets, not
    // spans, survive buffer growth and nested envelopes patch before their parent.
    internal (int Hash, int Payload) BeginEnvelope(Utf8JsonWriter writer, string format, int version)
    {
        writer.WriteStartObject();
        writer.WriteString("format", format); writer.WriteNumber("version", version);
        writer.WritePropertyName("sha256"); writer.Flush();
        int hash = checked(length + 1); // Opening quote of the fixed ASCII string.
        writer.WriteStringValue("0000000000000000000000000000000000000000000000000000000000000000");
        writer.WritePropertyName("payload"); writer.Flush();
        return (hash, length);
    }
    internal void EndEnvelope(Utf8JsonWriter writer, (int Hash, int Payload) start)
    {
        writer.Flush();
        using (RuleMetrics.Measure("save.encode.checksum"))
        {
            string hash = Convert.ToHexStringLower(SHA256.HashData(WrittenSpan[start.Payload..]));
            for (int i = 0; i < hash.Length; i++) buffer[start.Hash + i] = (byte)hash[i];
        }
        writer.WriteEndObject();
    }
    public void Dispose()
    {
        var previous = buffer; buffer = Array.Empty<byte>(); length = 0;
        if (previous.Length != 0) ArrayPool<byte>.Shared.Return(previous, clearArray: true);
    }
}
