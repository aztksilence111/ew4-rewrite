using System.Text.Json;
using System.Text;
using System.Runtime.InteropServices;

namespace Ew4.Persistence;

internal static class SaveJson
{
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
    internal static JsonDocument ParseOwned(byte[] bytes, int maximumDepth)
    {
        var reader = new Utf8JsonReader(bytes.AsSpan(), new JsonReaderOptions { MaxDepth = maximumDepth });
        // ParseValue owns a pooled copy, including when the reader was backed by
        // stack memory. Later checksum/deserialization never borrow caller bytes.
        var document = JsonDocument.ParseValue(ref reader);
        try
        {
            // ParseValue accepts one value; the file format accepts exactly one.
            if (reader.Read()) throw new JsonException("Trailing JSON value");
            return document;
        }
        catch { document.Dispose(); throw; }
    }
    // Borrowed only while the owning document is alive. .NET 10 exposes this
    // raw view publicly, avoiding both transcoding and another token scan.
    internal static ReadOnlySpan<byte> RawBytes(JsonElement value)
    {
        var bytes = JsonMarshal.GetRawUtf8Value(value);
        // JsonDocument can retain malformed UTF8 until a string is read.
        // GetRawText used to reject it before checking the checksum.
        _ = StrictUtf8.GetCharCount(bytes);
        return bytes;
    }
}
