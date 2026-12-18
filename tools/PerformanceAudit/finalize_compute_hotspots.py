"""Collect CPU/wall-clock evidence and prepare explicit cleanup for this phase."""
import argparse
import ast
import difflib
import json
from pathlib import Path
import shutil
from statistics import median
import sys
import zipfile

sys.dont_write_bytecode = True
from platform_pair import load, save, sha, source_files


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument('workspace', type=Path)
    parser.add_argument('runtime', type=Path)
    parser.add_argument('--collect', action='store_true')
    parser.add_argument('--cleanup-plan', action='store_true')
    parser.add_argument('--finish', action='store_true')
    args = parser.parse_args()
    root, runtime = args.workspace.resolve(), args.runtime.resolve()
    out = root / 'build/r-compute-hotspots-20261203'
    measured = runtime / 'build/r-compute-hotspots-20261203'
    qa = out / 'qa'
    if args.collect:
        before = load(measured / 'qa/before/source-inputs.json')
        after = load(measured / 'qa/stream-after/source-inputs.json')
        live = {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)}
        if live != after:
            raise ValueError('Current runtime drifted from timed source')
        changes = load(measured / 'source-changes.json')
        expected = {p['path']: (p['before'], p['after']) for p in changes['taskChanges']}
        actual = {p: (before.get(p), after.get(p)) for p in before.keys() | after.keys() if before.get(p) != after.get(p)}
        if actual != expected or len(actual) != 3:
            raise ValueError('Expected only three persistence/client runtime changes')
        timing_raw = load(measured / 'final-turn-comparison.json')
        phase_keys = ('save.encodeSession', 'save.encode.world', 'save.writeAndFlush', 'autoSave', 'ai.unitWork', 'lua.execute')
        timing_compact = {k: v for k, v in timing_raw.items() if k != 'pairs'}
        timing_compact['pairs'] = [dict(case=r['case'], sample=r['sample'], results=r['results'],
            phasesMsNestedDoNotAdd={side: {k: r['phasesMsNestedDoNotAdd'][side].get(k, 0) for k in phase_keys}
                                    for side in ('before', 'after')}) for r in timing_raw['pairs']]
        save(out / 'final-turn-comparison.json', timing_compact)
        for name in ('trace-comparison.json', 'cpu-before.json', 'cpu-after.json'):
            shutil.copyfile(measured / name, out / name)
        save(out / 'source-changes.json', changes)
        save(out / 'runtime-inputs.json', after)
        save(out / 'baseline-inputs.json', before)
        inputs = load(measured / 'qa/final-turn/inputs.json')
        save(out / 'measurement-inputs.json', inputs)
        if sha(Path(inputs['apk'])) != inputs['apkSha256'] or sha(Path(inputs['mod']) / 'mod.json') != inputs['modManifestSha256']:
            raise ValueError('Original input package or installed Mod changed')
        sample_reads = load(measured / 'qa/final-turn/mod-large-0-stream-after/content-reads.json')
        manifest = load(Path(inputs['mod']) / 'mod.json')
        mod_reads = {p: h for p, h in sample_reads.items() if p in manifest['files']}
        if any(sha(Path(inputs['mod']) / p) != h for p, h in mod_reads.items()):
            raise ValueError('Actually read Mod resource changed')
        save(out / 'mod-inputs.json', dict(key=Path(inputs['mod']).name, version=manifest['version'],
             manifestSha256=inputs['modManifestSha256'], actualModReads=mod_reads, actualContentReads=len(sample_reads)))
        timing = load(out / 'final-turn-comparison.json')
        details = []
        for case in (r['case'] for r in timing['summary']):
            rows = [r for r in timing['pairs'] if r['case'] == case]
            sides = {}
            for side in ('before', 'after'):
                sides[side] = {k: median(r['results'][side][k] for r in rows) for k in
                    ('dispatchMs', 'cpuMs', 'allocatedBytes', 'requestP50Ms', 'requestP95Ms', 'requestMaxMs',
                     'retainedManagedBytes', 'privateBytesAfterCollection')}
                sides[side]['requestGcCollections'] = [median(r['results'][side]['requestGcCollections'][g] for r in rows) for g in range(3)]
                sides[side]['absoluteLongestMs'] = max(r['results'][side]['requestMaxMs'] for r in rows)
                sides[side]['phasesMsNestedDoNotAdd'] = {k: median(r['phasesMsNestedDoNotAdd'][side].get(k, 0) for r in rows)
                    for k in ('save.encodeSession', 'save.encode.world', 'save.writeAndFlush', 'autoSave', 'ai.unitWork', 'lua.execute')}
            details.append(dict(case=case, independentPairs=len(rows), medians=sides,
                wallWins=sum(r['results']['after']['dispatchMs'] < r['results']['before']['dispatchMs'] for r in rows),
                cpuWins=sum(r['results']['after']['cpuMs'] < r['results']['before']['cpuMs'] for r in rows)))
        save(out / 'compute-summary.json', dict(errors=0, serial=True, drive='C', desktopOnly=True,
             fullMod=manifest['version'], summary=details, cpuIncludesBackgroundGc=True, cumulativeAllocationIsNotResidentMemory=True))
        functional = load(out / 'functional-checks.json')
        if any(r['exitCode'] or r['result'].get('errors', 0) for r in functional):
            raise ValueError('Functional verification failed')
        hosts = load(out / 'host-builds.json')
        if any(r['exitCode'] for r in hosts.values()):
            raise ValueError('Host compilation failed')
        host_inputs = load(out / 'host-inputs.json')
        host_runtime = load(out / 'host-runtime-inputs.json')
        host = qa / 'host/source'
        if host_runtime != after or any(sha(host / p) != h for p, h in after.items()):
            raise ValueError('Built host runtime differs from measured candidate')
        if any(sha(runtime / p) != h for p, h in host_inputs.items()):
            raise ValueError('Host inputs drifted from authoritative source')
        verify_dll = qa / 'verify-artifacts/bin/Ew4.Verify/release/Ew4.Verify.dll'
        test_sources = [p for p in (runtime / 'rewrite/Ew4.Verify').glob('*') if p.suffix in ('.cs', '.csproj')]
        if any(p.stat().st_mtime_ns > verify_dll.stat().st_mtime_ns for p in test_sources):
            raise ValueError('Verification source changed after the tested build')
        save(out / 'verified-build.json', dict(verifyAssemblySha256=sha(verify_dll),
             testSourcesPredateBuild=True, hostInputDrift=0, hostRuntimeDrift=0))
        trace = load(out / 'trace-comparison.json')['pairs'][0]
        diagnosis = load(measured / 'qa/final-diagnostic/turn-detail.json')
        save(out / 'diagnosis.json', dict(diagnosticOnly=True, notFormalTimingEvidence=True,
             topRequests=sorted(diagnosis['requestProfile'], key=lambda p: p['elapsedMs'], reverse=True)[:5],
             phasesMsNestedDoNotAdd=diagnosis['phasesMsNestedDoNotAdd']))
        # Keep failed alternatives as compact decision evidence, never claim
        # their timings or source changes as part of the final implementation.
        trial = load(measured / 'compute-turn-comparison.json')
        save(out / 'rejected-trials.json', dict(accepted=False, summary=trial['summary'],
            reason='Raw Lua stream/neighbor micro-optimizations and profile JSON cache did not yield sufficient CPU benefit; profile cache increased allocation. All reverted.',
            finalMoonSharpUnchanged=after['rewrite/Ew4.Legacy/vendor/MoonSharp.Interpreter.dll'] == before['rewrite/Ew4.Legacy/vendor/MoonSharp.Interpreter.dll']))
        patch = []
        for name in sorted(actual):
            patch.extend(difflib.unified_diff((measured / 'qa/before/source' / name).read_text(encoding='utf-8').splitlines(True),
                (runtime / name).read_text(encoding='utf-8').splitlines(True), fromfile='a/' + name, tofile='b/' + name))
        (out / 'implementation.patch').write_text(''.join(patch), encoding='utf-8')
        entries = {}
        for name in sorted(actual):
            entries['before/' + name] = measured / 'qa/before/source' / name
            entries['after/' + name] = runtime / name
        for name in ('ComputeHotspotChecks.cs', 'Program.cs'):
            entries['tests/' + name] = runtime / 'rewrite/Ew4.Verify' / name
        scripts = ('platform_pair.py', 'summarize_cpu_hotspots.py', 'finalize_compute_hotspots.py',
                   'navigation_workspace.py', 'NavigationRegression/Program.cs',
                   'NavigationRegression/NavigationRegression.csproj', 'NavigationRegression/fixtures/tyej0142-opening.json')
        for name in scripts:
            entries['tools/PerformanceAudit/' + name] = root / 'tools/PerformanceAudit' / name
            if name.endswith('.py'):
                ast.parse((root / 'tools/PerformanceAudit' / name).read_text(encoding='utf-8'))
        for path in sorted((measured / 'qa/moonsharp-source').glob('*.cs')):
            entries['rejected-trial-reference/MoonSharp/' + path.name] = path
        entries['rejected-trial-reference/MoonSharp/LICENSE.txt'] = runtime / 'rewrite/mod-kit/licenses/MoonSharp-LICENSE.txt'
        for name in ('Program.cs', 'MoonSharpStreamPatch.csproj', 'README.md'):
            entries['tools/MoonSharpStreamPatch/' + name] = root / 'tools/MoonSharpStreamPatch' / name
        archive = out / 'changed-source.zip'
        with zipfile.ZipFile(archive, 'w', compression=zipfile.ZIP_DEFLATED) as zipped:
            for name, path in sorted(entries.items()):
                zipped.write(path, name)
        test_inputs = {p.relative_to(runtime).as_posix(): sha(p) for p in test_sources}
        save(out / 'test-inputs.json', test_inputs)
        verification = dict(status='source-verified-awaiting-cleanup', errors=0, runtimeInputs=len(after), runtimeDrift=0,
            runtimeChanges=len(actual), serialPairs=len(timing['pairs']), continuousTrace=trace['traceProof'],
            traceAttacks=trace['results']['after']['attacks'],
            functionalChecks=sum(v for r in functional for k, v in r['result'].items() if k != 'errors' and isinstance(v, int)),
            webRelease=True, androidArm64Compile=True, phoneExecution=False, apkBuilt=False, renderingChanged=False,
            libraryUnchanged=True, archiveSha256=sha(archive),
            limits=['Windows desktop shared runtime; phone/older device and GPU not measured',
                    'Atomic scripts and remaining AI planning/commit pauses', 'Mixed scaling and low-memory long-running'])
        save(out / 'verification.json', verification)
        print(json.dumps(verification))
    if args.cleanup_plan:
        protected = {str(runtime / p): h for p, h in load(out / 'runtime-inputs.json').items()}
        protected.update({str(runtime / p): h for p, h in load(out / 'test-inputs.json').items()})
        inputs = load(out / 'measurement-inputs.json')
        protected[inputs['apk']] = inputs['apkSha256']
        protected[str(Path(inputs['mod']) / 'mod.json')] = inputs['modManifestSha256']
        for name, h in load(out / 'mod-inputs.json')['actualModReads'].items():
            protected[str(Path(inputs['mod']) / name)] = h
        for p in out.iterdir():
            if p.is_file() and not p.name.startswith('cleanup-'):
                protected[str(p)] = sha(p)
        for p in (root / 'tools/PerformanceAudit').glob('*.py'):
            if p.name in ('platform_pair.py', 'summarize_cpu_hotspots.py', 'finalize_compute_hotspots.py', 'navigation_workspace.py'):
                protected[str(p)] = sha(p)
        rows = [dict(path=p, sha256=h.upper()) for p, h in sorted(protected.items())]
        for side, workspace, target in (('c', runtime, measured), ('e', root, qa)):
            save(out / ('cleanup-' + side + '-plan.json'), dict(schema=1, workspace=str(workspace),
                 receipt=str(out / ('cleanup-' + side + '.json')), targets=[dict(path=str(target), testOnly=True)], protectedFiles=rows))
        print(json.dumps(dict(protectedFiles=len(rows), cleanupTargets=2)))
    if args.finish:
        receipts = [load(out / ('cleanup-' + side + '.json')) for side in ('c', 'e')]
        if any(r['phase'] != 'complete' or r['remaining'] or r['protectedChanges'] or not r['gitUnchanged'] for r in receipts):
            raise ValueError('Cleanup incomplete')
        after = load(out / 'runtime-inputs.json')
        if after != {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)}:
            raise ValueError('Final runtime drift')
        cleanup = {k: sum(r[k] or 0 for r in receipts) for k in ('files', 'bytes', 'remaining', 'protectedChanges')}
        cleanup['gitUnchanged'] = True
        verification = load(out / 'verification.json')
        verification.update(status='source-verified-cleaned', cleanup=cleanup)
        save(out / 'verification.json', verification)
        save(out / 'completion.json', dict(status='source-complete-unreleased', errors=0, runtimeInputs=len(after), runtimeDrift=0,
             runtimeChanges=3, apkBuilt=False, phoneExecution=False, report='../../reverse/R_COMPUTE_HOTSPOTS.md', cleanup=cleanup))
        print(json.dumps(dict(status=verification['status'], cleanup=cleanup)))


if __name__ == '__main__':
    main()
