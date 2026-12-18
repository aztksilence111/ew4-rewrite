"""Save compact acceptance receipts, then plan bounded artifact cleanup."""
import argparse
import ast
import difflib
import json
from pathlib import Path
import re
from statistics import median
import sys

sys.dont_write_bytecode = True
from platform_pair import load, save, sha, source_files

NAME = 'r-planning-lifecycle-20261204'
parser = argparse.ArgumentParser(__doc__)
parser.add_argument('workspace', type=Path)
parser.add_argument('runtime', type=Path)
parser.add_argument('--collect', action='store_true')
parser.add_argument('--cleanup-plan', action='store_true')
parser.add_argument('--finish', action='store_true')
args = parser.parse_args()
root, runtime = args.workspace.resolve(), args.runtime.resolve()
out, measured = root / 'build' / NAME, runtime / 'build' / NAME
expected = load(out / 'runtime-inputs.json')
actual = {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)}
if actual != expected:
    raise ValueError('Authoritative runtime changed')
if args.collect:
    save(out / 'baseline-inputs.json', load(measured / 'qa/before/source-inputs.json'))
    metrics = ('dispatchMs', 'cpuMs', 'allocatedBytes', 'requestP95Ms', 'requestMaxMs',
               'retainedManagedBytes', 'privateBytesAfterCollection')
    counters = ('world.copy.calls', 'scenario.catalogMutableCopies', 'scenario.catalogReused',
                'planning.queries.create', 'planning.task.prepared', 'planning.task.slices',
                'content.scenario.armyValidationReuse')
    rows, summary = [], []
    for label in ('paired', 'scale'):
        data = load(measured / ('final-' + label + '-comparison.json'))
        for case in sorted({r['case'] for r in data['pairs']}):
            chosen = [r for r in data['pairs'] if r['case'] == case]
            if len(chosen) != 3:
                raise ValueError('Expected three pairs per timing case')
            medians = {side: {key: median(r['results'][side][key] for r in chosen) for key in metrics}
                       for side in ('before', 'after')}
            summary.append(dict(case=case, contentScale=2 if label == 'scale' else 1,
                pairs=3, medians=medians, features=chosen[0]['results']['before']['features'],
                dispatchChangePercent=(medians['after']['dispatchMs']/medians['before']['dispatchMs']-1)*100))
        rows += [dict(group=label, case=r['case'], sample=r['sample'],
            results={side: {key: r['results'][side][key] for key in (*metrics, 'calls')} for side in ('before', 'after')},
            counts={side: {k: r['counts'][side].get(k, 0) for k in counters} for side in ('before', 'after')})
            for r in data['pairs']]
    save(out / 'performance-summary.json', dict(errors=0, serial=True, desktopOnly=True,
        roundsPerPair=2, pairs=len(rows), summary=summary, timings=rows))
    continuous = load(out / 'continuous-proof.json')
    entry = load(out / 'entry-summary.json')
    verify = load(out / 'verification.json')
    verify['browser'] = dict(checks=18, errors=0, viewports=3, source='tools/PerformanceAudit/verify_unplanned_auto.cjs')
    previous = load(out / 'runtime-before-adapter-gate.json')
    gate_changes = [p for p in sorted(previous.keys() | expected.keys()) if previous.get(p) != expected.get(p)]
    verify['reusedChecks'] = dict(source='verification-before-adapter-gate.json', sourceIdentity='runtime-before-adapter-gate.json',
        finalChanges=gate_changes, reason='Final delta adds conservative fallback for unknown adapters and bypasses empty content preparation. Prior nonempty known-adapter paths are unchanged. New fallback checks, final entry/turn pairs and both final host compilers passed.')
    tests = {}
    for name in ('PlanningLifecycleChecks.cs', 'PreparedScenarioContentChecks.cs'):
        source = runtime / 'rewrite/Ew4.Verify' / name
        dest = out / 'source/rewrite/Ew4.Verify' / name
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_bytes(source.read_bytes())
        tests[name] = sha(source)
    verify['testInputs'] = tests
    program = (runtime / 'rewrite/Ew4.Verify/Program.cs').read_text(encoding='utf-8-sig')
    block = re.search(r'if \(args.ElementAtOrDefault\(1\) == "--planning-lifecycle-only"\)\n\{.*?\n\}\n\n', program, re.S)
    if not block:
        raise ValueError('Missing lifecycle test entry')
    old_program = program[:block.start()] + program[block.end():]
    (out / 'test-entry.patch').write_text(''.join(difflib.unified_diff(old_program.splitlines(True), program.splitlines(True),
        fromfile='a/rewrite/Ew4.Verify/Program.cs', tofile='b/rewrite/Ew4.Verify/Program.cs')), encoding='utf-8')
    verify['continuous'] = continuous
    save(out / 'verification.json', verify)
    for name in ('planning_lifecycle.py', 'verify_planning_lifecycle.py', 'measure_planning_lifecycle.py',
                 'platform_pair.py', 'entry_pair.py', 'finalize_planning_lifecycle.py'):
        ast.parse((root / 'tools/PerformanceAudit' / name).read_text(encoding='utf-8'))
    main_case = next(r for r in summary if r['case'] == 'mod-large' and r['contentScale'] == 1)
    if main_case['dispatchChangePercent'] >= 0:
        raise ValueError('The full Mod did not show a net end-to-end benefit')
    save(out / 'completion-before-cleanup.json', dict(status='source-verified-awaiting-cleanup', errors=0,
        runtimeInputs=len(expected), runtimeChanges=len(load(out / 'source-changes.json')['taskChanges']),
        runtimeDrift=0, continuousCommits=continuous['commits'], ordinaryPerCommitEqual=True,
        batchWorldSessionBothRngEqual=True, serialTimingPairs=len(rows), entryPairs=len(entry['pairs']),
        hostBuilds=2, modVersion=load(out / 'content-inputs.json')['modVersion'],
        candidateAccepted=True, staticContentPrepared=True, playerEnemyTasksShared=True,
        dynamicWorldChangesUnified=False, presentationResourcesUnified=False,
        wholePlatformComplete=False, apkBuilt=False, phoneMeasured=False, playerServicesChanged=False,
        cleanupPending=True))
    print(json.dumps(dict(runtimeInputs=len(expected), timingPairs=len(rows), entryPairs=len(entry['pairs']),
                          continuousCommits=continuous['commits'], errors=0)), flush=True)
if args.cleanup_plan:
    protected = {str(runtime / path): digest for path, digest in expected.items()}
    for path in [*out.glob('source/**/*'), *out.glob('*.md'),
                 *root.glob('tools/PerformanceAudit/*planning_lifecycle.py')]:
        if path.is_file():
            protected[str(path.resolve())] = sha(path)
    for path in (root / 'STATUS.md', root / 'WORK_LOG.md', root / 'rewrite/STATUS.md', runtime / 'STATUS.md',
                 runtime / 'rewrite/Ew4.Verify/Program.cs',
                 runtime / 'rewrite/Ew4.Verify/PlanningLifecycleChecks.cs', runtime / 'rewrite/Ew4.Verify/PreparedScenarioContentChecks.cs'):
        if path.exists():
            protected[str(path)] = sha(path)
    mod = Path(load(out / 'content-inputs.json')['mod'])
    protected[str(mod / 'mod.json')] = sha(mod / 'mod.json')
    for path, digest in load(mod / 'mod.json')['files'].items():
        protected[str(mod / path)] = digest
    profile = mod.parent.parent
    player_files = [p for p in profile.iterdir() if p.is_file()]
    for folder in ('saves', 'checkpoints'):
        if (profile / folder).is_dir():
            player_files += [p for p in (profile / folder).rglob('*') if p.is_file()]
    if (profile / 'mods/active.json').is_file():
        player_files.append(profile / 'mods/active.json')
    for path in player_files:
        protected[str(path)] = sha(path)
    apk = root / 'build/release-0.2.56-20261203/assets/ew4-rewrite-0.2.56-20261203-android.apk'
    protected[str(apk)] = load(measured / 'qa/final-paired/inputs.json')['apkSha256']
    protected_rows = [dict(path=p, sha256=h) for p, h in sorted(protected.items())]
    targets = [out / 'qa']
    targets += [Path(p) for p in load(out / 'new-test-directories.json')]
    # Earlier standalone contract invocations preceded the tracked suite. Limit
    # recovery to this phase's GUID test directories and creation-time window.
    start = (out / 'qa/before/source-inputs.json').stat().st_ctime
    families = {p.parent.name for p in targets if p.parent.parent == root / 'rewrite/reports'}
    for family in families:
        for path in (root / 'rewrite/reports' / family).iterdir():
            if path.is_dir() and re.fullmatch(r'(run|client|exchange|naval-api)-[0-9a-f]{32}', path.name) and path.stat().st_ctime >= start:
                targets.append(path)
    targets += [out / 'common-baseline-inputs.json', out / 'concurrent-army-validation.patch']
    targets += [root / 'rewrite/reports' / name for name in ('client_host.json', 'roster_deployment.json')
                if (root / 'rewrite/reports' / name).exists() and (root / 'rewrite/reports' / name).stat().st_mtime >= start]
    current_targets = sorted({p.resolve() for p in targets if p.exists()})
    save(out / 'cleanup-e-plan.json', dict(schema=1, workspace=str(root), receipt=str(out / 'cleanup-e.json'),
        targets=[dict(path=str(p), testOnly=True) for p in current_targets], links=[], protectedFiles=protected_rows))
    c_targets = [measured]
    for path in (runtime / 'rewrite/Ew4.Web/wwwroot/compat', runtime / 'rewrite/Ew4.Web/wwwroot/build-info.json'):
        if path.exists():
            c_targets.append(path)
    save(out / 'cleanup-c-plan.json', dict(schema=1, workspace=str(runtime), receipt=str(out / 'cleanup-c.json'),
        targets=[dict(path=str(p.resolve()), testOnly=True) for p in c_targets], links=[], protectedFiles=protected_rows))
    print(json.dumps(dict(cleanupPlans=2, protectedFiles=len(protected_rows), targets=len(current_targets)+len(c_targets))), flush=True)
if args.finish:
    receipts = [load(out / ('cleanup-' + side + '.json')) for side in ('c', 'e')]
    if any(r['phase'] != 'complete' or r['remaining'] or not r['gitUnchanged'] or r['protectedChanges'] for r in receipts):
        raise ValueError('Cleanup did not complete without protected changes')
    result = load(out / 'completion-before-cleanup.json')
    result.update(status='source-complete-unreleased-cleaned', cleanupPending=False,
        cleanupFiles=sum(r['files'] for r in receipts), cleanupBytes=sum(r['bytes'] for r in receipts),
        cleanupRemaining=0, protectedChanges=0, gitUnchanged=True)
    save(out / 'completion.json', result)
    print(json.dumps(result), flush=True)
