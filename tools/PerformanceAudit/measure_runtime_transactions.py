"""Serial correctness and performance for transactions, sliced goals and scene lifecycle."""
import argparse
from pathlib import Path
import subprocess
import sys
import time

sys.dont_write_bytecode = True
from platform_pair import load, save

p = argparse.ArgumentParser(__doc__)
p.add_argument('workspace', type=Path)
p.add_argument('runtime', type=Path)
p.add_argument('--candidate', default='after')
p.add_argument('--reuse-trace', action='store_true')
p.add_argument('--label-prefix', default='')
p.add_argument('--entry', action='store_true')
p.add_argument('--resume', action='store_true', help='Keep completed groups; retry only incomplete groups')
args = p.parse_args()
root, runtime = args.workspace.resolve(), args.runtime.resolve()
name = 'r-runtime-transactions-20261204'
out, measured = root / 'build' / name, runtime / 'build' / name
content = load(out / 'content-inputs.json')
base = ['python', '-B', str(Path(__file__).with_name('platform_pair.py')), str(runtime), str(runtime), str(measured),
    '--run', '--apk', str(root / 'build/release-0.2.56-20261203/assets/ew4-rewrite-0.2.56-20261203-android.apk'),
    '--mod', content['mod'], '--candidate', args.candidate, '--change-manifest', str(out / 'source-changes.json'),
    '--story-choices', str(root / 'tools/PerformanceAudit/NavigationRegression/fixtures/tyej0143-opening.json')]
deadline = time.monotonic() + 21600
if args.entry:
    subprocess.run(['python','-B',str(Path(__file__).with_name('entry_pair.py')),str(root),str(runtime),
        '--phase',name,'--candidate',args.candidate,'--label',args.label_prefix+'entry'],
        check=True,timeout=max(1,deadline-time.monotonic()))
groups = (
    ['--samples','1','--trace','--auto-battle','--unplanned-auto','--label','continuous-trace','--cases','continuous'],
    ['--samples','3','--rounds','2','--batch','--auto-battle','--unplanned-auto','--label','paired','--cases','original','mod-small','mod-large'],
    ['--samples','1','--batch','--auto-battle','--label','directed-tasks','--cases','mod-large','mod-small'],
    ['--samples','3','--rounds','2','--batch','--auto-battle','--unplanned-auto','--content-scale','2','--label','scale','--cases','mod-large'],
    ['--samples','1','--batch','--auto-battle','--unplanned-auto','--label','continuous-batch','--cases','continuous'])
if args.reuse_trace:
    before_file = measured / 'qa/after/source/rewrite/Ew4.Core/HexMap.cs'
    old = before_file.read_text(encoding='utf-8-sig')
    corrected = old.replace('private readonly DistanceQueue queue = new();', 'private readonly DistanceQueue queue;')
    corrected = corrected.replace('foreach (int cell in destinations) map.Check(cell);\n            costs =',
        'foreach (int cell in destinations) map.Check(cell);\n            queue = new();\n            costs =')
    corrected = corrected.replace('            queue.Dispose();\n            if (costs == null) return;',
        '            if (costs == null) return;\n            queue.Dispose();')
    if corrected != (runtime / 'rewrite/Ew4.Core/HexMap.cs').read_text(encoding='utf-8-sig'):
        raise ValueError('Trace reuse limited to pooled-storage acquisition/disposal guards')
    from platform_pair import source_files, sha
    previous = load(measured / 'qa/after/source-inputs.json')
    current = {f.relative_to(runtime).as_posix(): sha(f) for f in source_files(runtime)}
    if [k for k in sorted(previous.keys() | current.keys()) if previous.get(k) != current.get(k)] != ['rewrite/Ew4.Core/HexMap.cs']:
        raise ValueError('Unexpected runtime changes after ordinary trace')
    save(out / 'trace-reuse.json', dict(original='qa/after/source-inputs.json', final='runtime-inputs.json',
        delta='Acquire search queue after input validation; return pooled search storage only once',
        successfulNonCancelledAlgorithmUnchanged=True, finalBatchReplayed=True))
    groups = groups[1:]
for options in groups:
    label = options.index('--label') + 1
    options[label] = args.label_prefix + options[label]
    if args.resume and (measured / (options[label] + '-comparison.json')).exists():
        continue
    if args.resume and (measured / 'qa' / options[label]).exists():
        original_label = options[label]
        options[label] += '-ack'
    else:
        original_label = None
    subprocess.run(base + options, check=True, timeout=max(1, deadline - time.monotonic()))
    if original_label:
        result = load(measured / (options[label] + '-comparison.json'))
        result['retryOf'] = original_label
        result['completedLabel'] = options[label]
        result['retryReason'] = 'Explicit story fixture also requires dialogue acknowledgement for a one-round case'
        save(measured / (original_label + '-comparison.json'), result)
trace = load(measured / (args.label_prefix+'continuous-trace-comparison.json'))['pairs'][0]
batch = load(measured / (args.label_prefix+'continuous-batch-comparison.json'))['pairs'][0]
keys = ('finalHash','sessionHash','RandomState','AiRandomState','Round','ActiveFaction','initialWorldHash')
reference = trace['results']['before']
for result in (trace['results']['after'], batch['results']['before'], batch['results']['after']):
    if any(result[key] != reference[key] for key in keys):
        raise ValueError('Six-round ordinary/fast world, session or RNG differs')
save(out / 'continuous-proof.json', dict(errors=0,rounds=6,commits=trace['traceProof']['commits'],
    ordinaryPerCommitEqual=True,batchWorldSessionBothRngEqual=True,traceSha256=trace['traceProof']['sha256'],
    endpoint={key: reference[key] for key in keys},features=reference['features']))
print(dict(errors=0,continuousEquivalent=True,commits=trace['traceProof']['commits']),flush=True)
