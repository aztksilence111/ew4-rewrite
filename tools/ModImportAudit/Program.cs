using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ew4.Mods;

// Reference a released runtime with -p:Ew4RuntimeRoot=<directory> to test its actual importer.
bool reseal = args.Length == 6 && args[4] == "--reseal";
if (args.Length is not (4 or 5) && !reseal)
    throw new ArgumentException("ModImportAudit <runtime-root> <package> <new-scratch> <report.json> [outer-build.zip | --reseal <new-output.ew4mod>]");
string runtime = Path.GetFullPath(args[0]), package = Path.GetFullPath(args[1]);
string scratch = Path.GetFullPath(args[2]), report = Path.GetFullPath(args[3]);
if (Directory.Exists(scratch)) throw new IOException("Use a new isolated scratch directory");
Directory.CreateDirectory(scratch);
string data = Path.Combine(runtime, "data");
byte[] Read(string path) => File.ReadAllBytes(path.StartsWith("frontend/", StringComparison.Ordinal)
    ? Path.Combine(runtime, "wwwroot", path[9..]) : Path.Combine(data, path));
string[] files = new[] { "original", "legacy", "client", "rewrite" }
    .Where(part => Directory.Exists(Path.Combine(data, part)))
    .SelectMany(part => Directory.EnumerateFiles(Path.Combine(data, part), "*", SearchOption.AllDirectories)
        .Where(path => part != "legacy" || Path.GetDirectoryName(path) == Path.Combine(data, part))
        .Select(path => Path.GetRelativePath(data, path).Replace('\\', '/')))
    .Concat(["frontend/conquest-pages.json", "frontend/city-names.json"]).ToArray();
var baseline = new ModBase(Read, files);
using var archive = ZipFile.OpenRead(package);
using var manifestStream = archive.GetEntry("mod.json")!.Open();
var manifest = JsonSerializer.Deserialize<ModManifest>(manifestStream, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
var results = new List<object>();
int checks = 0, failures = 0;
void Check(bool condition) { checks++; if (!condition) failures++; }

void Run(string label, ModBase content, string input, string? expectedError = null, bool activate = false, bool requireOriginalFiles = true, bool observeOnly = false, string? legacyExpectedError = null)
{
    string root = Path.Combine(scratch, label);
    var store = new ModStore(content, Path.Combine(root, "mods"), Path.Combine(root, "saves"));
    try
    {
        var imported = store.Import(input, manifest.Id, manifest.Name);
        if (!observeOnly) Check(expectedError == null);
        // Read the installed files directly before activating, since Read uses the currently active content.
        bool same = manifest.Files.All(p => File.Exists(Path.Combine(store.Root, imported.Key, p.Key))
            && Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(store.Root, imported.Key, p.Key)))) == p.Value);
        if (requireOriginalFiles) Check(same);
        if (activate)
        {
            store.Activate(imported.Key);
            Check(store.List().Single(m => m.Key == imported.Key).Active);
            Check(manifest.Files.All(p => Convert.ToHexStringLower(SHA256.HashData(store.Read(p.Key))) == p.Value));
            store.Activate(null);
        }
        results.Add(new { label, imported = true, activated = activate, content.Revision, imported.LogicRevision,
            imported.Files, originalOverlayPreserved = same });
    }
    catch (Exception error)
    {
        if (!observeOnly) Check(error.Message == expectedError || error.Message == legacyExpectedError);
        results.Add(new { label, imported = false, content.Revision, error = error.Message,
            expected = expectedError, type = error.GetType().Name });
    }
}

Run("released-raw", baseline, package, reseal ? "规则版本指纹不符" : null, activate: !reseal);
var prepared = StartupAssets.Prepare(baseline, Path.Combine(scratch, "startup-cache"));
Check(!prepared.Rebuilt);
Run("released-startup", prepared.Content, package, reseal ? "规则版本指纹不符" : null, activate: !reseal);
object? repacked = null;
if (reseal)
{
    string destination = Path.GetFullPath(args[5]);
    if (File.Exists(destination)) throw new IOException("Preserve the existing output; choose a new destination");
    string author = Path.Combine(scratch, "author");
    Directory.CreateDirectory(author);
    foreach (string path in manifest.Files.Keys)
    {
        string target = Path.GetFullPath(Path.Combine(author, path));
        if (!target.StartsWith(author + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Overlay path leaves the isolated author directory");
        var entry = archive.GetEntry(path) ?? throw new InvalidDataException("Missing overlay: " + path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var input = entry.Open();
        using var overlayOutput = File.Create(target);
        input.CopyTo(overlayOutput);
        overlayOutput.Flush();
    }
    var packer = new ModStore(prepared.Content, Path.Combine(scratch, "repacked-store"), Path.Combine(scratch, "repacked-saves"));
    packer.Seal(author, manifest.Id, manifest.Name, manifest.Version, manifest.Scenarios, manifest.Warnings);
    try
    {
        var regenerated = packer.Validate(author);
        Check(regenerated.Files.Count == manifest.Files.Count && manifest.Files.All(p => regenerated.Files.GetValueOrDefault(p.Key) == p.Value));
        Check(regenerated.BaseRevision == manifest.BaseRevision);
        Check(regenerated.Id == manifest.Id && regenerated.Name == manifest.Name && regenerated.Version == manifest.Version);
        Check(regenerated.Scenarios.SequenceEqual(manifest.Scenarios) && regenerated.Warnings.SequenceEqual(manifest.Warnings));
        var imported = packer.Import(author, manifest.Id, manifest.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        packer.Export(imported.Key, destination);
        Run("repacked-raw", baseline, destination, activate: true);
        Run("repacked-startup", prepared.Content, destination, activate: true);
        repacked = new { destination, sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(destination))),
            bytes = new FileInfo(destination).Length, originalLogicRevision = manifest.LogicRevision,
            regenerated.LogicRevision, regenerated.BaseRevision, regenerated.Files,
            originalPackageSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(package))) };
    }
    catch (Exception error)
    {
        failures++;
        Check(!File.Exists(destination));
        var resealedManifest = JsonSerializer.Deserialize<ModManifest>(File.ReadAllBytes(Path.Combine(author, "mod.json")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        repacked = new { destination, exported = false, contentValidationPassed = false,
            originalLogicRevision = manifest.LogicRevision, resealedManifest.LogicRevision,
            error = error.Message, type = error.GetType().Name,
            failedStage = "repack validation/import/export", resourceFiles = manifest.Files.Count,
            originalOverlayPreserved = manifest.Files.All(p => Convert.ToHexStringLower(
                SHA256.HashData(File.ReadAllBytes(Path.Combine(author, p.Key)))) == p.Value) };
    }
}
byte[] WithNewline(string path, string changed) => path == changed ? Read(path).Concat(Encoding.UTF8.GetBytes("\n")).ToArray() : Read(path);
var changedBase = new ModBase(path => WithNewline(path, "legacy/catalog.json"), files);
Check(changedBase.Revision != baseline.Revision);
Run("base-byte-difference", changedBase, package,
    $"Mod 的基础资源版本不匹配。当前 R 版使用 {changedBase.Revision}，此包需要 {manifest.BaseRevision}。请使用匹配的 R 版或联系作者重新打包",
    legacyExpectedError: "Mod格式或基础资源版本不匹配，请使用当前版本重新导入原资源");
var changedRule = new ModBase(path => WithNewline(path, "legacy/runtime_rule_tables.json"), files);
Check(changedRule.Revision == baseline.Revision);
Run("rule-byte-difference", changedRule, package, "规则版本指纹不符");
if (args.Length == 5) Run("outer-build-container", baseline, Path.GetFullPath(args[4]), requireOriginalFiles: false, observeOnly: true);
var output = new { runtimeAssembly = typeof(ModStore).Assembly.Location,
    runtimeMvid = typeof(ModStore).Assembly.ManifestModule.ModuleVersionId,
    packageSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(package))),
    baseline.Revision, manifest.BaseRevision, manifest.LogicRevision,
    startup = new { prepared.Rebuilt, prepared.CheckedFiles }, repacked, checks, failures, results };
Directory.CreateDirectory(Path.GetDirectoryName(report)!);
File.WriteAllText(report, JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(new { checks, failures, cases = results.Count }));
Environment.ExitCode = failures == 0 ? 0 : 1;
