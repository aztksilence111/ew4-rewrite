"""Deduplicate phone request details and make their capture limits explicit."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path


def summarize(source):
    raw = source.read_bytes()
    data = json.loads(raw.decode('utf-8-sig'))
    requests = sorted({r['id']: r for r in data['requests'] + data['turnRequests']}.values(), key=lambda r: r['id'])
    groups = {}
    for op in sorted({r['op'] for r in requests}):
        rows = [r for r in requests if r['op'] == op]
        phases, counts = Counter(), Counter()
        for row in rows:
            phases.update({k: v for k, v in row.get('backendMs', {}).items() if not k.endswith('.max')})
            counts.update(row.get('backendCounts', {}))
        groups[op] = dict(count=len(rows), dispatchMs=sum(r.get('dispatchMs', 0) for r in rows),
                          allocatedBytes=sum(r.get('backendRuntime', {}).get('allocatedThreadBytes', 0) for r in rows),
                          inclusivePhasesMs=dict(phases.most_common()), counts=dict(counts))
    return dict(input=source.name, sha256=hashlib.sha256(raw).hexdigest(), version=data['version'],
                device=data['device'], deviceSamples=data.get('deviceSamples'),
                capture=dict(uniqueRequests=len(requests), droppedRequests=data['droppedRequests'],
                             droppedTurnRequests=data['droppedTurnRequests'],
                             requestIdRange=[requests[0]['id'], requests[-1]['id']],
                             complete=False, reason='Prefix-only details saturated; late requests missing. Request arrays overlap by ID.'),
                turns=data['turns'], rendering=data['rendering'], groups=groups,
                caveats=['All four turn records are interrupted, not completed whole-turn measurements.',
                         'Inclusive phases overlap and cannot be added.',
                         'Cumulative allocations are not resident memory; renderer source bytes are not GPU transfer bytes.',
                         'Early requests are already slow before severe thermal status.'])


if __name__ == '__main__':
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument('input', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    result = summarize(args.input)
    args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print(json.dumps(dict(requests=result['capture'], operations={k: v['count'] for k, v in result['groups'].items()})))
