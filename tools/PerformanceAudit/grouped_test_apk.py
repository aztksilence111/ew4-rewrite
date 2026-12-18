"""Package the accepted grouped R runtime and authored 1916 groups for phone sampling."""
import argparse
import importlib.util
import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'tools'))
import build_republic_local_apk as package

RUNTIME_REPORTS = [ROOT / 'build/r-hotloops-20261214/summary.json',
                   ROOT / 'build/r-unit-work-20261214/summary.json']


def configure(number):
    package.DIAGNOSTICS = True
    package.OUT = ROOT / f'build/tyej-perf{number}-20261214'
    package.QA = package.OUT / 'qa'
    package.SOURCE = package.QA / 'source'
    package.APK = package.OUT / f'欧陆战争4-颓垣饿鸠-性能测试-perf{number}.apk'
    package.APP_ID = 'org.ew4.reconstruction.diagnostics.mt'
    package.VERSION = f'1.0.6-perf.{number}'
    package.CODE = 64 + number
    package.LABEL = '欧陆战争4：颓垣饿鸠 性能测试'
    package.COVER_APPROVAL = ROOT / 'output/imagegen/tyej-apk-cover-v1/approved.json'


def prepare():
    accepted_by_path = {}
    for report in RUNTIME_REPORTS:
        for row in package.read(report)['source']:
            accepted_by_path[row['path'].lower()] = row
    accepted = list(accepted_by_path.values())
    for row in accepted:
        if package.sha(Path(row['path'])).upper() != row['sha256'].upper():
            raise ValueError('Accepted runtime changed: ' + row['path'])
    package.prepare()
    package.save(package.OUT / 'runtime-evidence.json', {'reports': [str(p) for p in RUNTIME_REPORTS],
        'verifiedFocusedSources': accepted, 'fullSourceManifest': 'source-inputs.json'})
    stage = package.QA / 'packaged-mod'
    source = ROOT / '颓垣饿鸠/source/conquests/1916-legion/ai_groups.py'
    spec = importlib.util.spec_from_file_location('authored_ai_groups', source)
    groups = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(groups)
    receipt = groups.apply(stage)
    assert receipt['applied'] and receipt['countries'] == 65 and receipt['groups'] == 27
    package.save(package.OUT / 'ai-groups.json', receipt)
    helper = package.QA / 'seal-helper'
    helper.mkdir()
    (helper / 'Seal.csproj').write_text('''<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
  <ItemGroup><ProjectReference Include="../source/rewrite/Ew4.Mods/Ew4.Mods.csproj" /></ItemGroup>
</Project>
''', encoding='utf-8')
    (helper / 'Program.cs').write_text('''using System.Text.Json;
using Ew4.Mods;
var data = Path.GetFullPath(args[0]); var stage = Path.GetFullPath(args[1]);
byte[] BaseRead(string path) => File.ReadAllBytes(Path.Combine(data, path));
var baseline = new ModBase(BaseRead, Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories)
    .Select(path => Path.GetRelativePath(data, path).Replace('\\\\', '/')));
var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
var manifest = JsonSerializer.Deserialize<ModManifest>(File.ReadAllBytes(Path.Combine(stage, "mod.json")), options)!;
var store = new ModStore(baseline, Path.Combine(args[2], "mods"), Path.Combine(args[2], "saves"));
store.Seal(stage, manifest.Id, "欧陆战争4：颓垣饿鸠", manifest.Version + "-groups.1", manifest.Scenarios, manifest.Warnings);
byte[] Read(string path) => File.Exists(Path.Combine(stage, path)) ? File.ReadAllBytes(Path.Combine(stage, path)) : BaseRead(path);
var content = baseline.Content(Read, manifest.Scenarios.Union(baseline.Scenarios));
var start = content.Start("conquest16", "l16ce", null, null, null, 123, 456);
var world = start.Session.World;
if (world.Cells.Count != 21488 || world.Units.Count != 529 || world.Factions.Count != 65
    || world.Factions.Count(f => f.AiGroupId != null) != 65 || world.Factions.Select(f => f.AiGroupId).Distinct().Count() != 27)
    throw new InvalidDataException("Packaged 1916 groups did not bind completely");
Console.WriteLine(JsonSerializer.Serialize(new { cells = world.Cells.Count, units = world.Units.Count, factions = world.Factions.Count, groups = 27, errors = 0 }));
''', encoding='utf-8')
    log = package.QA / 'seal.log'
    with log.open('w', encoding='utf-8') as output:
        result = subprocess.run(['dotnet', 'run', '--project', str(helper), '-c', 'Release', '--',
            str(package.SOURCE / 'rewrite/data'), str(stage), str(package.QA / 'seal-profile')],
            stdout=output, stderr=subprocess.STDOUT, timeout=21600)
    if result.returncode:
        raise RuntimeError('\n'.join(log.read_text(encoding='utf-8', errors='replace').splitlines()[-12:]))
    manifest = package.read(stage / 'mod.json')
    inputs = package.read(package.OUT / 'source-inputs.json')
    inputs['baseModVersion'] = inputs['modVersion']
    inputs['baseModKey'] = inputs['modKey']
    inputs.update(modVersion=manifest['version'], modKey=package.sha(stage / 'mod.json'),
        modLogicRevision=manifest['logicRevision'], modFiles=manifest['files'], authoredAiGroups=receipt,
        acceptedRuntimeReports=[str(p) for p in RUNTIME_REPORTS])
    package.save(package.OUT / 'source-inputs.json', inputs)
    package.save(package.QA / 'packaged-mod.json', {'key': inputs['modKey'],
        'bytes': sum((stage / name).stat().st_size for name in manifest['files'])})
    # Only the extension registration and authored group file change content.
    baseline = package.read(ROOT / '颓垣饿鸠/source/baseline.json')
    original = package.read(ROOT / baseline['installedMod'] / 'mod.json')
    delta = [name for name, digest in inputs['modFiles'].items() if original['files'].get(name) != digest]
    assert set(delta) == {'rewrite/extension.json', 'rewrite/ai-groups.json'}
    package.save(package.OUT / 'content-delta.json', {'baseKey': inputs['baseModKey'], 'modKey': inputs['modKey'],
        'changedOrAddedFiles': delta, 'removedFiles': list(set(original['files']) - set(inputs['modFiles'])),
        'groups': receipt, 'allOtherContentPreserved': True})
    print(json.dumps({'groupedPackagePrepared': True, 'modKey': inputs['modKey'], 'groups': 27, 'delta': delta}), flush=True)


def verify():
    package.verify()
    receipt = package.read(package.OUT / 'verification.json')
    native_sampling = (package.SOURCE / 'rewrite/Ew4.Android/PerformanceDiagnostics.cs').read_text(encoding='utf-8-sig')
    assert 'PeriodicTimer(TimeSpan.FromSeconds(5))' in native_sampling and 'count < 360' in native_sampling
    for abi in ['arm64-v8a', 'x86_64']:
        probe = package.QA / 'diagnostic-assemblies' / abi
        core = (probe / 'Ew4.Core.dll').read_bytes()
        client = (probe / 'Ew4.Client.dll').read_bytes()
        for marker in [b'CopiedConfigurationIdentity', b'CertifyUnitCopies',
            b'GroupAiController', b'IndependentFactionExecutor', b'StartIndependentFaction', b'LayerWork', b'pruneGlobal',
            b'DetachedUnitSnapshot', b'InheritMovementMaps', b'SelectGoalInputs', b'ConstructionCopied', b'get_TerrainIdentity']:
            assert marker in core, (abi, marker)
        for marker in ['ai.groups.goalInputs', 'ai.independent.localPatchesCommitted', 'ai.independent.windowsObserved',
                       'navigation.layeredInheritedMaps', 'ai.candidateBaseOwnedReuse', 'ai.production.emptyRecruitmentSitesSkipped']:
            assert marker.encode('utf-16-le') in core
        assert b'RoundGroupWorkers' in client and b'RoundIndependentWorkers' in client
        for name in ['Ew4.Core', 'Ew4.Client', 'Ew4.Android']:
            actual = package.sha(probe / (name + '.dll'))
            candidates = list((package.QA / 'android-artifacts').rglob(name + '.dll'))
            assert any(package.sha(path) == actual for path in candidates), (abi, name, 'assembly source mismatch')
    receipt.update(groupArchitectureAbis=['arm64-v8a', 'x86_64'], groupCountries=65, groupCount=27,
        groupedRuntimeAssemblyBuildMatch=True, nativeSamplingLimitMinutes=30,
        productionAndUnitLayerOptimizationsVerified=True)
    package.save(package.OUT / 'verification.json', receipt)
    print(json.dumps({'groupedRuntimeVerified': True, 'abis': receipt['groupArchitectureAbis'], 'groups': 27}), flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument('action', choices=['prepare', 'build', 'verify', 'cleanup-plan'])
    parser.add_argument('--sample-number', type=int, default=22)
    args = parser.parse_args()
    configure(args.sample_number)
    {'prepare': prepare, 'build': package.build, 'verify': verify, 'cleanup-plan': package.cleanup_plan}[args.action]()
