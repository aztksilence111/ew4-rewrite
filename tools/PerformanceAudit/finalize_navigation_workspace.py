"""Save reviewable navigation results and prepare a bounded artifact cleanup plan."""
import argparse
import ast
import difflib
import json
from pathlib import Path
from statistics import median
import zipfile
import sys
import shutil

sys.dont_write_bytecode = True

from platform_pair import load, save, sha, source_files
from navigation_workspace import TASK_FILES


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument('workspace', type=Path)
    parser.add_argument('runtime', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--collect', action='store_true')
    parser.add_argument('--cleanup-plan', action='store_true')
    parser.add_argument('--finish', action='store_true')
    args = parser.parse_args()
    root, runtime, out = (p.resolve() for p in (args.workspace, args.runtime, args.output))
    if root / 'build' not in out.parents:
        parser.error('Output must be below workspace/build')
    qa = out / 'qa'
    measured = runtime / 'build' / out.name
    if args.collect:
        if measured != out:
            for name in ('isolated-turn-comparison.json', 'continuous-comparison.json'):
                shutil.copyfile(measured / name, out / name)
            if load(measured / 'qa/shared-after/source-inputs.json') != load(qa / 'shared-after/source-inputs.json'):
                raise ValueError('Cross-drive candidate identity mismatch')
        e_rows = load(qa / 'isolated-turn/progress.json')
        save(out / 'excluded-e-io.json', dict(excludedFromTimingConclusion=True, reason='E-drive synchronous write/Flush dominated',
             largePairs=[dict(sample=p['sample'], sides={side: dict(dispatchMs=p['results'][side]['dispatchMs'],
                 requestMaxMs=p['results'][side]['requestMaxMs'],
                 writeAndFlushMs=p['phasesMsNestedDoNotAdd'][side].get('save.writeAndFlush', 0))
                 for side in ('before', 'after')}) for p in e_rows if p['case'] == 'mod-large']))
        candidate = load(qa / 'shared-after/source-inputs.json')
        baseline = load(qa / 'shared-before/source-inputs.json')
        actual = {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)}
        live_drift = [p for p in actual.keys() | candidate.keys() if actual.get(p) != candidate.get(p)]
        if any(p in TASK_FILES for p in live_drift):
            raise ValueError('Navigation task source changed after certification')
        if live_drift and (actual != load(out / 'live-inputs.json') or load(out / 'live-integration.json')['errors']):
            raise ValueError('Latest concurrent source needs a separate integration check')
        changed = {p for p in baseline.keys() | candidate.keys() if baseline.get(p) != candidate.get(p)}
        if changed != set(TASK_FILES):
            raise ValueError('Unexpected task changes')
        save(out / 'runtime-inputs.json', candidate)
        save(out / 'baseline-inputs.json', baseline)
        library = 'rewrite/Ew4.Legacy/vendor/MoonSharp.Interpreter.dll'
        library_paths = []
        for folder in (measured / 'qa/shared-before/artifacts', measured / 'qa/shared-after/artifacts',
                       qa / 'host/web-artifacts'):
            library_paths.extend(folder.rglob('MoonSharp.Interpreter.dll'))
        if not library_paths or any(sha(p) != candidate[library] for p in library_paths):
            raise ValueError('Inherited Lua stack dependency drift')
        save(out / 'dependency-inheritance.json', dict(errors=0, sha256=candidate[library],
             compiledCopies=len(library_paths), unchangedFromTurnLatency=True))
        save(out / 'measurement-inputs.json', load(measured / 'qa/isolated-turn/inputs.json'))
        save(out / 'measurement-location.json', dict(profilesAndOutputs=str(measured), formalDrive='C',
             sourceIdenticalAcrossDrives=True, excludedDrive='E'))
        timing = load(out / 'isolated-turn-comparison.json')
        diagnostic = measured / 'qa/diagnostic'
        detail = load(diagnostic / 'turn-detail.json')
        allocation = load(diagnostic / 'allocation-profile.json')
        small = {side: sorted(load(measured / ('qa/diagnostic-small-' + side + '/turn-detail.json'))['requestProfile'],
                             key=lambda r: r['elapsedMs'], reverse=True)[:2] for side in ('before', 'after')}
        save(out / 'diagnosis.json', dict(diagnosticOnly=True, notTimingEvidence=True, sampledTypeBytesNotExact=True,
             topRequests=sorted(detail['requestProfile'], key=lambda r: r['elapsedMs'], reverse=True)[:6],
             smallSeparateAttribution=small,
             sampledTypes=allocation['types'][:12], navigationCounts={k: v for k, v in detail['counts'].items()
                                                                    if k.startswith('navigation.')}))
        memory = []
        for case in (s['case'] for s in timing['summary']):
            rows = [p for p in timing['pairs'] if p['case'] == case]
            sides = {}
            for side in ('before', 'after'):
                sides[side] = {k: median(p['results'][side][k] for p in rows)
                              for k in ('requestP50Ms', 'retainedManagedBytes', 'privateBytesAfterCollection')}
                sides[side]['requestGcCollections'] = [median(p['results'][side]['requestGcCollections'][g]
                                                            for p in rows) for g in range(3)]
                sides[side]['navigationCounts'] = {k: median(p['counts'][side].get(k, 0) for p in rows)
                    for k in sorted({k for p in rows for k in p['counts'][side] if k.startswith('navigation.')})}
            memory.append(dict(case=case, medians=sides))
        save(out / 'memory-and-work.json', dict(desktopOnly=True, retentionAfterTimedRequests=True,
             privateBytesAreNotAndroidPss=True, summary=memory))
        functional = load(out / 'functional-checks.json')
        if len(functional) != 6 or any(r['exitCode'] or r['result']['errors'] for r in functional):
            raise ValueError('Functional checks incomplete')
        host = load(out / 'host-builds.json')
        if any(r['exitCode'] for r in host.values()):
            raise ValueError('Host build failed')
        if (out / 'host-runtime-inputs.json').exists() and load(out / 'host-runtime-inputs.json') != actual:
            raise ValueError('Latest host compilation runtime drift')
        host_inputs = load(out / 'host-inputs.json')
        test_inputs = load(out / 'test-inputs.json')
        host_drift = [p for p, h in host_inputs.items() if not (runtime / p).is_file() or sha(runtime / p) != h]
        test_drift = [p for p, h in test_inputs.items() if not (runtime / p).is_file() or sha(runtime / p) != h]
        if host_drift or any(p.endswith('/UnitNavigationChecks.cs') or p.endswith('/SearchWorkspaceChecks.cs') for p in test_drift):
            raise ValueError('Task host/test source changed after certification')
        trace = load(out / 'continuous-comparison.json')
        proof = trace['pairs'][0]['traceProof']
        guard = load(out / 'manifest-guard.json')
        if not guard['rejectedMixedSource'] or guard['createdTestDirectory']:
            raise ValueError('Mixed-source timing guard failed')
        patch = []
        for name in TASK_FILES:
            before = (qa / 'shared-before/source' / name).read_text(encoding='utf-8').splitlines(True)
            after = (runtime / name).read_text(encoding='utf-8').splitlines(True)
            patch.extend(difflib.unified_diff(before, after, fromfile='a/' + name, tofile='b/' + name))
        (out / 'implementation.patch').write_text(''.join(patch), encoding='utf-8')
        archive = out / 'changed-source.zip'
        entries = {}
        for name in TASK_FILES:
            entries['runtime/' + name] = runtime / name
            entries['before/' + name] = qa / 'shared-before/source' / name
        for row in load(out / 'source-changes.json')['concurrentChanges']:
            entries['common/' + row['path']] = qa / 'shared-after/source' / row['path']
        for name in live_drift:
            entries['integration/' + name] = qa / 'live-integration/source' / name
            if name in candidate:
                entries['certified/' + name] = qa / 'shared-after/source' / name
        for name in ('Program.cs', 'platform_pair.py'):
            entries['measured-driver/' + name] = qa / 'benchmark-driver' / name
        for name in ('UnitNavigationChecks.cs', 'SearchWorkspaceChecks.cs'):
            entries['tests/' + name] = qa / 'host/source/rewrite/Ew4.Verify' / name
        tools = ('platform_pair.py', 'navigation_workspace.py', 'finalize_navigation_workspace.py',
                 'NavigationRegression/Program.cs', 'NavigationRegression/NavigationRegression.csproj',
                 'NavigationRegression/README.md', 'NavigationRegression/fixtures/tyej0142-opening.json', 'README.md')
        for name in tools:
            entries['tools/PerformanceAudit/' + name] = root / 'tools/PerformanceAudit' / name
        for name in tools[:3]:
            ast.parse((root / 'tools/PerformanceAudit' / name).read_text(encoding='utf-8'))
        with zipfile.ZipFile(archive, 'w', compression=zipfile.ZIP_DEFLATED) as zipped:
            for name, path in sorted(entries.items()):
                zipped.write(path, name)
        save(out / 'source-archive.json', dict(path=archive.name, sha256=sha(archive), files=len(entries),
             commonSourcesAreNotTaskChanges=True))
        verify = dict(status='source-verified-awaiting-cleanup', errors=0, runtimeInputs=len(candidate),
            runtimeDrift=len(live_drift), taskRuntimeDrift=0, latestIntegrationDrift=0,
            taskChanges=len(TASK_FILES), commonConcurrentChanges=len(load(out / 'source-changes.json')['concurrentChanges']),
            functionalChecks=sum(v for row in functional for k, v in row['result'].items()
                                 if k != 'errors' and isinstance(v, int)), serialPairs=len(timing['pairs']),
            continuousTrace=proof, continuousAttacks=trace['pairs'][0]['results']['after']['attacks'],
            webRelease=True, androidArm64Compile=True, apkBuilt=False, phoneExecution=False,
            hostInputs=len(host_inputs), hostDrift=0, testInputs=len(test_inputs), testDrift=len(test_drift),
            hostRuntimeInputBasis='host-runtime-inputs.json', hostRuntimeDrift=0,
            postFreezeConcurrentChanges=live_drift, postFreezeTestChanges=test_drift,
            sourceArchiveSha256=sha(archive), mixedSourceGuard=True,
            allocationReductionVerified=True, tailLatencyAcceptance=False, residentMemoryReductionVerified=False,
            readyForRelease=False,
            unverified=['phone/older devices', 'mixed unit/faction/event growth', 'low-memory long running',
                        'atomic turn-end/script/commit pauses', 'actual packaged import/bundled equivalence'],
            timingLimit='Windows .NET; serial alternating; cumulative allocation is not resident memory')
        save(out / 'verification.json', verify)
        print(json.dumps({k: verify[k] for k in ('errors', 'runtimeInputs', 'taskChanges', 'functionalChecks', 'serialPairs', 'continuousTrace')}))
    if args.cleanup_plan:
        protected = {str(runtime / p): h for p, h in load(out / ('live-inputs.json' if (out / 'live-inputs.json').exists()
                                                               else 'runtime-inputs.json')).items()}
        protected.update({str(runtime / p): h for p, h in load(out / 'test-inputs.json').items()
                          if (runtime / p).is_file() and sha(runtime / p) == h})
        inputs = load(out / 'measurement-inputs.json')
        protected[inputs['apk']] = inputs['apkSha256']
        protected[inputs['mod']] = inputs['modManifestSha256']
        for p in out.iterdir():
            if p.is_file() and not p.name.startswith('cleanup-'):
                protected[str(p)] = sha(p)
        for p in (root / 'tools/PerformanceAudit').glob('*.py'):
            if p.name in ('platform_pair.py', 'navigation_workspace.py', 'finalize_navigation_workspace.py'):
                protected[str(p)] = sha(p)
        targets = [dict(path=str(qa), testOnly=True)]
        cache = root / 'tools/PerformanceAudit/__pycache__'
        allowed = {'platform_pair.cpython-310.pyc', 'navigation_workspace.cpython-310.pyc'}
        if cache.exists() and all(p.name in allowed for p in cache.iterdir()):
            targets.append(dict(path=str(cache), testOnly=True))
        save(out / 'cleanup-e-plan.json', dict(schema=1, workspace=str(root), receipt=str(out / 'cleanup-e.json'),
             targets=targets, protectedFiles=[dict(path=p, sha256=h.upper()) for p, h in sorted(protected.items())]))
        if measured != out:
            save(out / 'cleanup-c-plan.json', dict(schema=1, workspace=str(runtime), receipt=str(out / 'cleanup-c.json'),
                 targets=[dict(path=str(measured), testOnly=True)],
                 protectedFiles=[dict(path=p, sha256=h.upper()) for p, h in sorted(protected.items())]))
        print(json.dumps(dict(cleanupTargets=len(targets), protectedFiles=len(protected))))
    if args.finish:
        receipts = [load(out / ('cleanup-' + side + '.json')) for side in ('c', 'e')]
        for receipt in receipts:
            if receipt['phase'] != 'complete' or receipt['remaining'] or receipt['protectedChanges'] or not receipt['gitUnchanged']:
                raise ValueError('Cleanup incomplete')
        expected = load(out / ('live-inputs.json' if (out / 'live-inputs.json').exists() else 'runtime-inputs.json'))
        actual = {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)}
        if actual != expected:
            raise ValueError('Live runtime drifted after cleanup')
        if any(not (runtime / p).is_file() or sha(runtime / p) != h for p, h in load(out / 'host-inputs.json').items()):
            raise ValueError('Host source drifted after cleanup')
        verify = load(out / 'verification.json')
        verify['status'] = 'source-verified-cleaned'
        verify['cleanup'] = {k: sum(r[k] or 0 for r in receipts) for k in ('files', 'bytes', 'remaining', 'protectedChanges')}
        verify['cleanup']['gitUnchanged'] = all(r['gitUnchanged'] for r in receipts)
        save(out / 'verification.json', verify)
        save(out / 'completion.json', dict(status='source-complete-unreleased', errors=0,
             report='../../reverse/R_NAVIGATION_WORKSPACE.md', verification='verification.json',
             apkBuilt=False, phoneExecution=False, runtimeInputs=len(actual), runtimeDrift=0,
             runtimeInputBasis='live-inputs.json' if (out / 'live-inputs.json').exists() else 'runtime-inputs.json',
             performanceInputBasis='runtime-inputs.json', performanceSnapshotDrift=verify['runtimeDrift'],
             taskChanges=3, cleanup=verify['cleanup']))
        print(json.dumps(dict(status=verify['status'], runtimeDrift=0, cleanup=verify['cleanup'])))


if __name__ == '__main__':
    main()
