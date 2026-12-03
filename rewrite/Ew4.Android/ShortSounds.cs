using Android.Media;
using System.Text.Json;

namespace Ew4.Android;

public sealed partial class MainActivity
{
    private readonly ShortSounds shortSounds = new();

    // SoundPool owns decoded short samples and mixes them independently of the
    // WebView/game request threads. Content is read only during preparation.
    private sealed class ShortSounds : IDisposable
    {
        private readonly object gate = new();
        private readonly Dictionary<string, int> samples = new(StringComparer.Ordinal);
        private readonly HashSet<int> ready = new();
        private readonly Queue<int> streams = new();
        private SoundPool? pool;
        private int session;
        private bool visible = true, disposed;

        public int Prepare(string json, Func<string, byte[]> read, string cache)
        {
            if (json.Length > 65536) return 0;
            string[] files;
            try { files = JsonSerializer.Deserialize<string[]>(json) ?? []; }
            catch (JsonException) { return 0; }
            if (files.Length > 512 || files.Any(f => string.IsNullOrWhiteSpace(f) || f.Length > 200
                || f.Contains('/') || f.Contains('\\') || f.Contains("..", StringComparison.Ordinal)
                || !(f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)))) return 0;
            int token;
            lock (gate)
            {
                if (disposed) return 0;
                Reset(); token = ++session;
                using var attributes = new AudioAttributes.Builder()!.SetUsage(AudioUsageKind.Game)!
                    .SetContentType(AudioContentType.Sonification)!.Build();
                using var builder = new SoundPool.Builder();
                pool = builder.SetMaxStreams(12)!.SetAudioAttributes(attributes)!.Build();
                pool!.LoadComplete += (_, e) =>
                {
                    lock (gate) if (!disposed && token == session && e.Status == 0) ready.Add(e.SampleId);
                };
            }
            _ = Task.Run(() =>
            {
                foreach (string file in files.Distinct(StringComparer.Ordinal))
                {
                    lock (gate) if (disposed || token != session) return;
                    string? temporary = null;
                    try
                    {
                        byte[] bytes = read("sounds/" + file);
                        if (bytes.Length == 0 || bytes.Length > 8 * 1024 * 1024) continue;
                        // load(path) opens its own descriptor before returning;
                        // the native asynchronous decoder retains that descriptor.
                        temporary = Path.Combine(cache, "ew4-sound-" + Guid.NewGuid().ToString("N"));
                        File.WriteAllBytes(temporary, bytes);
                        lock (gate)
                        {
                            if (disposed || token != session) return;
                            int sample = pool!.Load(temporary, 1);
                            if (sample != 0) samples[file] = sample;
                        }
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or Java.Lang.Exception)
                    { global::Android.Util.Log.Warn("EW4", "Native short sound unavailable: " + file); }
                    finally
                    {
                        if (temporary != null)
                            try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    }
                }
            });
            return token;
        }

        public bool Play(int token, string file, float volume)
        {
            lock (gate)
            {
                if (disposed || token != session || !visible || pool == null || !float.IsFinite(volume)
                    || volume <= 0 || !samples.TryGetValue(file, out int sample) || !ready.Contains(sample)) return false;
                int stream = pool.Play(sample, Math.Clamp(volume, 0, 1), Math.Clamp(volume, 0, 1), 1, 0, 1);
                if (stream == 0) return false;
                streams.Enqueue(stream);
                while (streams.Count > 12) pool.Stop(streams.Dequeue());
                return true;
            }
        }
        public void Clear(int token)
        {
            lock (gate) if (token == session) Stop();
        }
        private void Stop()
        {
            while (streams.TryDequeue(out int stream)) pool?.Stop(stream);
        }
        public void SetVisible(bool value)
        {
            lock (gate) { visible = value; if (!value) Stop(); }
        }
        private void Reset()
        {
            Stop(); pool?.Release(); pool?.Dispose(); pool = null; samples.Clear(); ready.Clear();
        }
        public void Release(int token)
        {
            lock (gate) if (token == session) { ++session; Reset(); }
        }
        public void ReleaseCurrent()
        {
            lock (gate) { ++session; Reset(); }
        }
        public void Dispose()
        {
            lock (gate) { disposed = true; ++session; Reset(); }
        }
    }
}
