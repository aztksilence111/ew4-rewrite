"""Serial full-feature, original, small and growing-content acceptance for one source identity."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
import time

sys.dont_write_bytecode = True
from platform_pair import load, save

p = argparse.ArgumentParser(__doc__)
p.add_argument('workspace', type=Path)
p.add_argument('runtime', type=Path)
p.add_argument('--candidate', default='safe')
p.add_argument('--reuse-trace', action='store_true', help='Reuse only the proven nonempty path after the exact empty-content guard')
p.add_argument('--label-prefix', default='')
args = p.parse_args()
root, runtime = args.workspace.resolve(), args.runtime.resolve()
name = 'r-planning-lifecycle-20261204'
out, measured = root / 'build' / name, runtime / 'build' / name
if load(out / 'verification.json').get('runtimeDrift') != 0:
    raise ValueError('Functional and host checks must finish first')
content = load(out / 'content-inputs.json')
base = ['python', str(Path(__file__).with_name('platform_pair.py')), str(runtime), str(runtime), str(measured),
    '--run', '--apk', str(root / 'build/release-0.2.56-20261203/assets/ew4-rewrite-0.2.56-20261203-android.apk'),
    '--mod', content['mod'], '--baseline', 'before', '--candidate', args.candidate,
    '--change-manifest', str(out / 'source-changes.json'),
    '--story-choices', str(root / 'tools/PerformanceAudit/NavigationRegression/fixtures/tyej0143-opening.json')]
prefix = args.label_prefix
if prefix and not prefix.replace('-', '').isalnum():
    p.error('Invalid label prefix')
if args.reuse_trace:
    prior = load(out / 'runtime-before-empty-fastpath.json')
    current = load(out / 'runtime-inputs.json')
    delta = [k for k in prior.keys() | current.keys() if prior.get(k) != current.get(k)]
    path = 'rewrite/Ew4.Client/ClientContent.cs'
    old = (measured / 'qa/safe/source' / path).read_text(encoding='utf-8-sig')
    new = (runtime / path).read_text(encoding='utf-8-sig')
    if delta != [path] or new.replace('        if (world.ScenarioEvents.Count == 0) return world;\n', '', 1) != old:
        raise ValueError('Trace reuse is limited to the exact empty-content guard')
    trace_data = load(measured / 'continuous-trace-comparison.json')
    if trace_data['pairs'][0]['results']['before']['features']['scenarioEvents'] <= 0:
        raise ValueError('Trace did not exercise nonempty content')
    save(out / 'trace-reuse.json', dict(source='runtime-before-empty-fastpath.json', changedFile=path,
        exactDelta='Return unchanged world before preparing empty event content', appliesToEmptyTraceInput=False,
        finalBatchWillBeReplayed=True))
deadline = time.monotonic() + 21600
groups = [
    ['--samples', '3', '--rounds', '2', '--batch', '--auto-battle', '--unplanned-auto', '--label', 'paired',
     '--cases', 'original', 'mod-small', 'mod-large'],
    ['--samples', '3', '--rounds', '2', '--batch', '--auto-battle', '--unplanned-auto', '--content-scale', '2',
     '--label', 'scale', '--cases', 'mod-large'],
    ['--samples', '1', '--batch', '--auto-battle', '--unplanned-auto', '--label', 'continuous-batch', '--cases', 'continuous']]
if not args.reuse_trace:
    groups.insert(0, ['--samples', '1', '--trace', '--auto-battle', '--unplanned-auto', '--label', 'continuous-trace', '--cases', 'continuous'])
for options in groups:
    i = options.index('--label') + 1
    options[i] = prefix + options[i]
    subprocess.run(base + options, check=True, timeout=max(1, deadline - time.monotonic()))
trace = load(measured / (('continuous-trace' if args.reuse_trace else prefix+'continuous-trace') + '-comparison.json'))['pairs'][0]
batch = load(measured / (prefix + 'continuous-batch-comparison.json'))['pairs'][0]
keys = ('finalHash', 'sessionHash', 'Round', 'ActiveFaction', 'RandomState', 'AiRandomState', 'initialWorldHash')
reference = trace['results']['before']
for result in (trace['results']['after'], batch['results']['before'], batch['results']['after']):
    if any(result[k] != reference[k] for k in keys):
        raise ValueError('Ordinary/fast six-round endpoints or RNG differ')
save(out / 'continuous-proof.json', dict(errors=0, rounds=6, ordinaryPerCommitEqual=True,
    batchWorldSessionBothRngEqual=True, commits=trace['traceProof']['commits'],
    traceSha256=trace['traceProof']['sha256'], endpoint={k: reference[k] for k in keys},
    features=reference['features']))
print(json.dumps(dict(continuousEquivalent=True, commits=trace['traceProof']['commits'])), flush=True)
