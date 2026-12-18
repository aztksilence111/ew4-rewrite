"""Summarize perf.15 cumulative metrics and bounded details without runtime edits."""
from collections import Counter
from pathlib import Path
import hashlib
import json
from statistics import median

source = Path('reverse/phone-performance-20261203-perf15/inputs/ew4-r-performance-20261203-210607.json')
raw = source.read_bytes()
d = json.loads(raw.decode('utf-8-sig'))
assert d['metricsVersion'] == 3
details = sorted({r['id']: r for r in d['requests'] + d['turnRequests']}.values(), key=lambda r: r['id'])
totals = d['requestTotals']
samples = d.get('deviceSamples') or []
groups = []
for key, value in d['requestGroups'].items():
    if key == 'overflow':
        groups.append(dict(group='overflow', **value))
    else:
        route, op, round_number = json.loads(key)
        groups.append(dict(route=route, op=op, round=round_number, **value))
ops = {}
for op in sorted({g.get('op') for g in groups if g.get('op')}):
    rows = [g for g in groups if g.get('op') == op]
    phases, counts = Counter(), Counter()
    for g in rows:
        phases.update({k: v for k, v in g['backendMs'].items() if not k.endswith('.max')})
        counts.update(g['backendCounts'])
    retained = [r for r in details if r['op'] == op]
    times = sorted(r.get('dispatchMs', 0) for r in retained)
    ops[op] = dict(count=sum(g['count'] for g in rows), dispatchMs=sum(g['dispatchMs'] for g in rows),
        retainedDetails=len(retained), retainedMedianMs=median(times) if times else None,
        retainedMaxMs=max(times, default=None), phasesMsNestedDoNotAdd=dict(phases.most_common()), counts=dict(counts))
summary = dict(version=d['version'], appVersion=d['device']['version'], inputSha256=hashlib.sha256(raw).hexdigest(),
    startedAt=d['startedAt'], endedBecause=d['endedBecause'], device={k:d['device'].get(k) for k in ['model','socModel','refreshHz','browser']},
    capture=dict(allFinishedRequests=totals['count'], retainedUniqueDetails=len(details),
        evictedRequestDetails=d['droppedRequests'], evictedTurnDetails=d['droppedTurnRequests'],
        groupCount=len(groups), overflow='overflow' in d['requestGroups']),
    requestTotals=totals, operations=ops, groups=groups,
    turns=d['turns'], rendering=d['rendering'], frameGaps=d['frameGaps'],
    samples=dict(count=len(samples), first=samples[0] if samples else None, last=samples[-1] if samples else None,
        thermalStatuses=sorted({s['thermalStatus'] for s in samples if s.get('thermalStatus') is not None}),
        peakPssKiB=max((s.get('processPssKiB') or 0 for s in samples), default=0)),
    slowestRetained=sorted(details, key=lambda r:r.get('dispatchMs',0), reverse=True)[:12],
    caveats=['Cumulative totals cover evicted details; retained P50/max are biased first/tail windows, not whole-session distributions.',
        'Phases overlap; .max is maximum invocation, not an additional phase.',
        'Gameplay/content differ from perf.14; do not claim cross-report end-to-end speedup.'])
output = Path('build/r-autobattle-territory-20261203/perf15-summary.json')
output.write_text(json.dumps(summary, ensure_ascii=False, indent=2)+'\n', encoding='utf-8')
print(json.dumps(dict(capture=summary['capture'], dispatchMs=totals['dispatchMs'],
    operations={k:dict(count=v['count'],ms=round(v['dispatchMs'])) for k,v in ops.items()},
    turns=d['turns'], rendering={k:v for k,v in d['rendering'].items() if not isinstance(v,list)}, samples=summary['samples']), ensure_ascii=True))
