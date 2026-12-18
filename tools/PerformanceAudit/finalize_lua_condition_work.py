"""Retain compact Lua-condition evidence and clean only this phase's isolated outputs."""
import argparse
import ast
import difflib
import json
from pathlib import Path
from statistics import median
import sys
import zipfile

sys.dont_write_bytecode = True
from platform_pair import load, save, sha, source_files, compare

NAME = 'r-lua-condition-work-20261203'
TASK = {'rewrite/Ew4.Client/ClientGame.cs', 'rewrite/Ew4.Legacy/ExtensionScriptRuntime.cs'}
PHASES = ('lua.execute', 'lua.load', 'lua.initialize', 'lua.context', 'lua.newScript',
          'autoSave', 'ai.unitWork', 'commit', 'execute')
COUNTS = ('lua.execute.calls', 'lua.conditionExecutions', 'lua.conditionCacheHits',
          'lua.conditionDependencyMisses', 'lua.conditionFullStateFallbacks', 'lua.conditionUncacheable',
          'lua.conditionCacheEvictedContexts', 'lua.conditionCacheEvictedKeys')


def identity(runtime):
    return {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)}


def compact_timing(data):
    result = {k: v for k, v in data.items() if k != 'pairs'}
    result['pairs'] = [dict(case=row['case'], sample=row['sample'], results=row['results'],
        phasesMsNestedDoNotAdd={side: {k: row['phasesMsNestedDoNotAdd'][side].get(k, 0) for k in PHASES}
                              for side in ('before', 'after')},
        counts={side: {k: row['counts'][side].get(k, 0) for k in COUNTS} for side in ('before', 'after')})
        for row in data['pairs']]
    return result


def compact_request(row):
    result = {k: row[k] for k in ('call', 'op', 'round', 'faction', 'elapsedMs', 'allocatedBytes')}
    result['phasesMsNestedDoNotAdd'] = {k: row['phasesMsNestedDoNotAdd'].get(k, 0)
        for k in (*PHASES, 'lua.run', 'eventsAndReconcile')}
    result['counts'] = {k: row['counts'].get(k, 0) for k in COUNTS}
    return result


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument('workspace', type=Path)
    parser.add_argument('runtime', type=Path)
    parser.add_argument('--collect', action='store_true')
    parser.add_argument('--cleanup-plan', action='store_true')
    parser.add_argument('--finish', action='store_true')
    args = parser.parse_args()
    root, runtime = args.workspace.resolve(), args.runtime.resolve()
    out, measured = root / 'build' / NAME, runtime / 'build' / NAME
    qa = out / 'qa'
    if args.collect:
        before = load(measured / 'qa/before/source-inputs.json')
        after = load(measured / 'qa/bounded-after/source-inputs.json')
        if identity(runtime) != after:
            raise ValueError('Authoritative runtime drifted from measured candidate')
        changed = {p for p in before.keys() | after.keys() if before.get(p) != after.get(p)}
        if changed != TASK:
            raise ValueError('Unexpected runtime changes: ' + str(changed))
        manifest_changes = load(measured / 'source-changes.json')['taskChanges']
        if {r['path']: (r['before'], r['after']) for r in manifest_changes} != {p: (before[p], after[p]) for p in changed}:
            raise ValueError('Task manifest differs from measured runtime changes')
        save(out / 'runtime-inputs.json', after)
        save(out / 'source-changes.json', load(measured / 'source-changes.json'))
        timing = compact_timing(load(measured / 'bounded-turn-comparison.json'))
        save(out / 'final-turn-comparison.json', timing)
        summaries = []
        for case in ('original', 'mod-small', 'mod-large'):
            rows = [r for r in timing['pairs'] if r['case'] == case]
            if len(rows) != 5:
                raise ValueError('Expected five independent pairs per case')
            sides = {}
            for side in ('before', 'after'):
                sides[side] = {k: median(r['results'][side][k] for r in rows) for k in
                    ('dispatchMs', 'cpuMs', 'allocatedBytes', 'requestP95Ms', 'requestMaxMs',
                     'retainedManagedBytes', 'privateBytesAfterCollection')}
                sides[side]['requestGcCollections'] = [median(r['results'][side]['requestGcCollections'][g] for r in rows) for g in range(3)]
                sides[side]['absoluteLongestMs'] = max(r['results'][side]['requestMaxMs'] for r in rows)
                sides[side]['phasesMsNestedDoNotAdd'] = {k: median(r['phasesMsNestedDoNotAdd'][side][k] for r in rows) for k in PHASES}
                sides[side]['counts'] = {k: median(r['counts'][side][k] for r in rows) for k in COUNTS}
            summaries.append(dict(case=case, pairs=len(rows), medians=sides,
                wallWins=sum(r['results']['after']['dispatchMs'] < r['results']['before']['dispatchMs'] for r in rows)))
        save(out / 'summary.json', dict(errors=0, desktopOnly=True, cumulativeAllocationIsNotResidency=True, summary=summaries))
        fixed = compact_timing(load(measured / 'small-fixed-steps-comparison.json'))
        save(out / 'small-fixed-steps.json', fixed)
        trace = load(measured / 'trace-comparison.json')['pairs'][0]
        save(out / 'trace-proof.json', dict(errors=0, equivalent=True, traceProof=trace['traceProof'],
             before=trace['results']['before'], after=trace['results']['after'], diagnosticOnly=True))
        diagnostics = {}
        for side in ('before', 'after'):
            data = load(measured / ('qa/diagnostic-' + side + '/turn-detail.json'))
            requests = data['requestProfile']
            top = [compact_request(p) for p in sorted(requests, key=lambda p: p['elapsedMs'], reverse=True)[:6]]
            diagnostics[side] = dict(topRequests=top,
                eventChoices=[compact_request(p) for p in requests if p['op'] == 'event_choice'],
                phasesMsNestedDoNotAdd={k: data['phasesMsNestedDoNotAdd'].get(k, 0) for k in PHASES})
        compare(load(measured / 'qa/diagnostic-before/turn.json'), load(measured / 'qa/diagnostic-after/turn.json'))
        save(out / 'diagnosis.json', dict(diagnosticOnly=True, notFormalTimingEvidence=True, results=diagnostics))
        inputs = load(measured / 'qa/bounded-turn/inputs.json')
        if sha(root / 'tools/PerformanceAudit/NavigationRegression/Program.cs') != inputs['driverSha256'] \
                or sha(root / 'tools/PerformanceAudit/platform_pair.py') != inputs['pairToolSha256'] \
                or sha(root / 'tools/PerformanceAudit/NavigationRegression/fixtures/tyej0142-opening.json') != inputs['storyChoicesSha256']:
            raise ValueError('Measurement tools or explicit story fixture drifted')
        if sha(Path(inputs['apk'])) != inputs['apkSha256'] or sha(Path(inputs['mod']) / 'mod.json') != inputs['modManifestSha256']:
            raise ValueError('Original workload inputs changed')
        save(out / 'measurement-inputs.json', inputs)
        reads = load(measured / 'qa/bounded-turn/mod-large-0-bounded-after/content-reads.json')
        manifest = load(Path(inputs['mod']) / 'mod.json')
        mod_reads = {p: h for p, h in reads.items() if p in manifest['files']}
        if any(sha(Path(inputs['mod']) / p) != h for p, h in mod_reads.items()):
            raise ValueError('Actually read Mod files changed')
        save(out / 'mod-inputs.json', dict(version=manifest['version'], actualModReads=mod_reads))
        test_inputs = load(out / 'verified-test-inputs.json')
        if any(sha(runtime / p) != h for p, h in test_inputs.items()):
            raise ValueError('Test sources changed since tested build')
        if test_inputs != load(out / 'test-inputs.json') or sha(qa / 'verify-artifacts/bin/Ew4.Verify/release/Ew4.Verify.dll') != load(out / 'verified-build.json')['verifyAssemblySha256']:
            raise ValueError('Verification sources or tested assembly drifted')
        functional = load(out / 'functional-checks.json')
        if any(r['exitCode'] or r['result'].get('errors', 0) for r in functional):
            raise ValueError('Functional checks failed')
        host = qa / 'host/source'
        if load(out / 'host-runtime-inputs.json') != after or any(sha(host / p) != h for p, h in after.items()):
            raise ValueError('Host compiled another runtime')
        if any(sha(runtime / p) != h for p, h in load(out / 'host-inputs.json').items()):
            raise ValueError('Host source drift')
        if any(r['exitCode'] for r in load(out / 'host-builds.json').values()):
            raise ValueError('Host compilation failed')
        patch, entries = [], {}
        for name in sorted(TASK):
            old, new = measured / 'qa/before/source' / name, runtime / name
            patch.extend(difflib.unified_diff(old.read_text(encoding='utf-8').splitlines(True),
                new.read_text(encoding='utf-8').splitlines(True), fromfile='a/' + name, tofile='b/' + name))
            entries['before/' + name], entries['after/' + name] = old, new
        (out / 'implementation.patch').write_text(''.join(patch), encoding='utf-8')
        for name in ('Program.cs', 'ConditionSchedulingChecks.cs', 'ConditionIdentityCacheChecks.cs', 'ExtensionChecks.cs'):
            entries['tests/' + name] = runtime / 'rewrite/Ew4.Verify' / name
        for name in ('platform_pair.py', 'navigation_workspace.py', 'finalize_lua_condition_work.py',
                     'NavigationRegression/Program.cs', 'NavigationRegression/NavigationRegression.csproj',
                     'NavigationRegression/fixtures/tyej0142-opening.json'):
            entries['tools/PerformanceAudit/' + name] = root / 'tools/PerformanceAudit' / name
            if name.endswith('.py'):
                ast.parse(entries['tools/PerformanceAudit/' + name].read_text(encoding='utf-8'))
        with zipfile.ZipFile(out / 'changed-source.zip', 'w', compression=zipfile.ZIP_DEFLATED) as zipped:
            for name, path in sorted(entries.items()):
                zipped.write(path, name)
        trials = {name: load(measured / (name + '-comparison.json'))['summary'] for name in ('scope-trial', 'tracked-trial')}
        save(out / 'implementation-trials.json', dict(exploratoryOnly=True, summary=trials))
        checks = sum(v for r in functional for k, v in r['result'].items() if k != 'errors' and isinstance(v, int))
        save(out / 'verification.json', dict(status='source-verified-awaiting-cleanup', errors=0,
             runtimeInputs=len(after), runtimeChanges=len(changed), runtimeDrift=0,
             serialPairs=len(timing['pairs']), functionalChecks=checks,
             additionalFixedStepPairs=len(fixed['pairs']),
             continuousTrace=trace['traceProof'], traceAttacks=trace['results']['after']['attacks'],
             webRelease=True, androidArm64Compile=True, apkBuilt=False, phoneExecution=False,
             renderingChanged=False, libraryUnchanged=before['rewrite/Ew4.Legacy/vendor/MoonSharp.Interpreter.dll'] == after['rewrite/Ew4.Legacy/vendor/MoonSharp.Interpreter.dll'],
             archiveSha256=sha(out / 'changed-source.zip')))
        print(json.dumps(load(out / 'verification.json')))
    if args.cleanup_plan:
        protected = {str(runtime / p): h for p, h in load(out / 'runtime-inputs.json').items()}
        protected.update({str(runtime / p): h for p, h in load(out / 'test-inputs.json').items()})
        inputs = load(out / 'measurement-inputs.json')
        protected[inputs['apk']] = inputs['apkSha256']
        protected[str(Path(inputs['mod']) / 'mod.json')] = inputs['modManifestSha256']
        protected.update({str(Path(inputs['mod']) / p): h for p, h in load(out / 'mod-inputs.json')['actualModReads'].items()})
        for p in out.iterdir():
            if p.is_file() and p.name != 'TASK.md' and not p.name.startswith('cleanup-'):
                protected[str(p)] = sha(p)
        for name in ('platform_pair.py', 'navigation_workspace.py', 'finalize_lua_condition_work.py'):
            p = root / 'tools/PerformanceAudit' / name
            protected[str(p)] = sha(p)
        rows = [dict(path=p, sha256=h.upper()) for p, h in sorted(protected.items())]
        for side, workspace, target in (('c', runtime, measured), ('e', root, qa)):
            targets = [dict(path=str(target), testOnly=True)]
            if side == 'e':
                targets.append(dict(path=str(out / 'TASK.md'), testOnly=True))
            save(out / ('cleanup-' + side + '-plan.json'), dict(schema=1, workspace=str(workspace),
                receipt=str(out / ('cleanup-' + side + '.json')), targets=targets, protectedFiles=rows))
        print(json.dumps(dict(protectedFiles=len(rows), cleanupTargets=3)))
    if args.finish:
        receipts = [load(out / ('cleanup-' + side + '.json')) for side in ('c', 'e')]
        if any(r['phase'] != 'complete' or r['remaining'] or r['protectedChanges'] or not r['gitUnchanged'] for r in receipts):
            raise ValueError('Cleanup incomplete')
        if identity(runtime) != load(out / 'runtime-inputs.json'):
            raise ValueError('Final runtime source drift')
        cleanup = {k: sum(r[k] or 0 for r in receipts) for k in ('files', 'bytes', 'remaining', 'protectedChanges')}
        cleanup['gitUnchanged'] = True
        verification = load(out / 'verification.json')
        verification.update(status='source-verified-cleaned', cleanup=cleanup)
        save(out / 'verification.json', verification)
        save(out / 'completion.json', dict(status='source-complete-unreleased', errors=0,
             runtimeInputs=verification['runtimeInputs'], runtimeChanges=2, runtimeDrift=0,
             apkBuilt=False, phoneExecution=False, report='../../reverse/R_LUA_CONDITION_WORK.md', cleanup=cleanup))
        print(json.dumps(dict(status=verification['status'], cleanup=cleanup)))


if __name__ == '__main__':
    main()
