using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Ew4.Mods;

internal static class PackagedModChecks
{
    public static object Run(string root, string package, string output)
    {
        int checks = 0;
        void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
            checks++;
        }
        Directory.CreateDirectory(output);
        string data = Path.Combine(root, "rewrite/data");
        var baseline = new ModBase(p => File.ReadAllBytes(Path.Combine(data, p)),
            Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(data, p).Replace('\\', '/')));
        using var archive = ZipFile.OpenRead(package);
        byte[] ReadEntry(string name)
        {
            using var source = archive.GetEntry(name)!.Open();
            using var destination = new MemoryStream();
            source.CopyTo(destination);
            return destination.ToArray();
        }
        byte[] manifestBytes = ReadEntry("mod.json");
        using var manifest = JsonDocument.Parse(manifestBytes);
        int reads = 0, imageReads = 0;
        long bytes = archive.Entries.Where(e => e.FullName != "mod.json").Sum(e => e.Length);
        var packaged = new PackagedMod(baseline, manifestBytes, path =>
        {
            reads++;
            if (path.EndsWith(".png", StringComparison.Ordinal)) imageReads++;
            return ReadEntry(path);
        }, bytes);
        string key = Convert.ToHexStringLower(SHA256.HashData(manifestBytes));
        Check(packaged.Key == key, "Packaged identity must equal the imported manifest identity");
        string mods = Path.Combine(output, "mods"), saves = Path.Combine(output, "saves");
        var store = new ModStore(baseline, mods, saves, packaged);
        Check(reads == 0, "Cold construction must not read or validate Mod payloads");
        Check(!Directory.EnumerateFiles(mods, "*", SearchOption.AllDirectories).Any(), "Cold construction must not unpack the Mod");
        var listed = store.List();
        Check(listed.Length == 1 && listed[0].Key == key && listed[0].Active, "Packaged Mod must be active");
        Check(listed[0].LogicRevision == manifest.RootElement.GetProperty("logicRevision").GetString(), "Keep the existing save identity");
        store.Activate(key);
        Check(reads == 0, "Selecting packaged content must not initialize or validate its resources");
        // Reproduce a perf.3 upgrade with a persisted active key and an old installed folder.
        string oldFolder = Path.Combine(mods, key);
        Directory.CreateDirectory(oldFolder);
        File.WriteAllText(Path.Combine(oldFolder, "mod.json"), "old-copy-should-not-be-opened");
        var restored = new ModStore(baseline, mods, saves, packaged);
        Check(reads == 0 && restored.List().Length == 1 && restored.List()[0].Active, "Upgrade must use packaged content directly");
        var stages = new List<string>();
        restored.PrepareGame(stages.Add);
        Check(stages.Count >= 6, "Report each rule initialization stage");
        int initializationImageReads = imageReads;
        int preparedReads = reads;
        restored.PrepareGame(stages.Add);
        Check(reads == preparedReads, "Prepare the game only once");
        using var catalog = JsonDocument.Parse(restored.Dispatch("/api/catalog", "{}"));
        Check(catalog.RootElement.GetProperty("ok").GetBoolean(), "Actual Mod catalog must load");
        Check(catalog.RootElement.GetProperty("data").GetProperty("scenarios").EnumerateArray()
            .Any(s => s.GetProperty("id").GetString() == "conquest7"), "Keep the Yunnan conquest entry");
        string plainCatalog = restored.Dispatch("/api/catalog", "{}");
        using (var metrics = Ew4.Client.ClientRequestMetrics.Begin())
        {
            Check(restored.Dispatch("/api/catalog", "{}") == plainCatalog, "Request metrics preserve the response bytes");
            Check(metrics.Snapshot().ContainsKey("command") && metrics.Snapshot().ContainsKey("serialize")
                && metrics.Snapshot().ContainsKey("storeQueue") && metrics.Snapshot().ContainsKey("clientQueue"),
                "Request metrics include command, serialization and both queues");
            using var nested = Ew4.Client.ClientRequestMetrics.Begin();
            using (Ew4.Client.ClientRequestMetrics.Measure("nested")) { }
            Check(nested.Snapshot().ContainsKey("nested") && !metrics.Snapshot().ContainsKey("nested"),
                "Nested request metrics remain separate");
            Check(Task.Run(() => Ew4.Client.ClientRequestMetrics.Measure("other-thread") == null).GetAwaiter().GetResult(),
                "Synchronous request metrics do not leak into another thread");
        }
        Check(Ew4.Client.ClientRequestMetrics.Measure("disabled") == null, "Request metrics stop at scope exit");
        Check(!Directory.EnumerateDirectories(mods).Any(d => Path.GetFileName(d).StartsWith(".staging-", StringComparison.Ordinal)),
            "No import staging directory may be created");
        try { restored.Delete(key); throw new InvalidOperationException("Packaged content was deletable"); }
        catch (InvalidDataException) { checks++; }
        string export = Path.Combine(output, "exported.ew4mod");
        restored.Export(key, export);
        using var exported = ZipFile.OpenRead(export);
        Check(exported.Entries.Count == manifest.RootElement.GetProperty("files").EnumerateObject().Count() + 1, "Export includes all packaged files");
        using var exportedManifest = exported.GetEntry("mod.json")!.Open();
        using var copied = new MemoryStream();
        exportedManifest.CopyTo(copied);
        Check(copied.ToArray().SequenceEqual(manifestBytes), "Export preserves the sealed manifest");
        var imported = new ModStore(baseline, Path.Combine(output, "imported-mods"), Path.Combine(output, "imported-saves"));
        var importedInfo = imported.Import(package, "ignored", "ignored");
        Check(importedInfo.Key == key, "Import and bundled launch use the same sealed package");
        imported.Activate(key);
        var scenarios = manifest.RootElement.GetProperty("scenarios").EnumerateArray().Select(s => s.GetString()!).ToArray();
        // Seed before initialization: diplomacy and opening scripts also derive state from RNG.
        var bundledStart = baseline.Content(restored.Read, scenarios).Start("conquest7", "c15yn", null, null, null, 1926, 1946);
        var importedStart = baseline.Content(imported.Read, scenarios).Start("conquest7", "c15yn", null, null, null, 1926, 1946);
        Check(Ew4.Persistence.WorldSave.Encode(bundledStart.Session.World).SequenceEqual(Ew4.Persistence.WorldSave.Encode(importedStart.Session.World)),
            "Imported and bundled Mod have byte-identical opening worlds with identical initialization seeds");
        return new { checks, errors = 0, coldPayloadReads = 0, warmPayloadReads = 0, initializationImageReads,
            initializationStages = stages, resources = listed[0].Files };
    }
}
