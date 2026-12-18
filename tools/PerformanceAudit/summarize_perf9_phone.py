"""Summarize the original phone report without mixing desktop measurements."""
import collections
import hashlib
import json
from pathlib import Path
import statistics


def aggregate(rows):
    phases = collections.Counter()
    counts = collections.Counter()
    runtime = collections.Counter()
    for row in rows:
        phases.update({k: v for k, v in row.get('backendMs', {}).items()
                       if not k.endswith('.max')})
        counts.update(row.get('backendCounts', {}))
        runtime.update({k: v for k, v in row.get('backendRuntime', {}).items()
                        if k in ('allocatedThreadBytes', 'processCpuMs', 'gc0', 'gc1', 'gc2')
                        and isinstance(v, (int, float))})
    return {
        'requests': len(rows),
        'dispatchMs': sum(r.get('dispatchMs', 0) for r in rows),
        'phasesMsNestedDoNotAdd': dict(phases),
        'counts': dict(counts),
        'runtimeCumulative': dict(runtime),
    }


def main():
    root = Path(__file__).resolve().parents[2]
    source = Path(r'C:\Users\WIN11\Downloads\ew4-r-performance-20261128-201812.json')
    original = source.read_bytes()
    digest = hashlib.sha256(original).hexdigest()
    report = json.loads(original.decode('utf-8-sig'))
    archive = root / 'reverse/phone-performance-20261128/inputs' / source.name
    archive.parent.mkdir(parents=True, exist_ok=True)
    if archive.exists() and archive.read_bytes() != original:
        raise ValueError('Existing original report differs; refusing to overwrite')
    if not archive.exists():
        archive.write_bytes(original)
    assert hashlib.sha256(archive.read_bytes()).hexdigest() == digest
    turns = report['turnRequests']
    groups = collections.defaultdict(list)
    for row in turns:
        groups[row.get('context', {}).get('activeFaction', 'unknown')].append(row)
    factions = []
    for faction, rows in groups.items():
        factions.append(dict(faction=faction, firstId=rows[0]['id'], lastId=rows[-1]['id'],
                             progressAfter=rows[-1].get('progressAfter'), **aggregate(rows)))
    actions = {}
    for op in sorted({a['op'] for a in report['actions']}):
        rows = [a for a in report['actions'] if a['op'] == op]
        actions[op] = {'count': len(rows), 'dispatchMedianMs': statistics.median(
            a['dispatchMs'] for a in rows)}
    samples = report['deviceSamples']
    summary = {
        'source': str(source), 'archivedOriginal': str(archive),
        'bytes': len(original), 'sha256': digest,
        'schema': report['schema'], 'metricsVersion': report['metricsVersion'],
        'build': report['version'], 'startedAt': report['startedAt'],
        'endedBecause': report['endedBecause'], 'device': report['device'],
        'turns': report['turns'], 'turnAggregate': aggregate(turns),
        'turnRequestStatuses': dict(collections.Counter(r.get('status') for r in turns)),
        'requestStatuses': dict(collections.Counter(r.get('status') for r in report['requests'])),
        'dropped': {k: v for k, v in report.items() if k.startswith('dropped')},
        'factions': factions, 'actions': actions,
        'slowestTurnRequests': [
            {k: r.get(k) for k in ('id', 'dispatchMs', 'context', 'progressAfter',
                                  'backendCounts', 'backendMs', 'backendRuntime')}
            for r in sorted(turns, key=lambda r: r.get('dispatchMs', 0), reverse=True)[:5]],
        'deviceSamples': samples, 'frameGaps': report['frameGaps'],
        'longTasks': report['longTasks'],
        'rendering': {k: report['rendering'][k] for k in
                      ('frames', 'totalCpuMs', 'maxCpuMs', 'uploads', 'evictions')},
        'limits': ['Nested phase times must not be added.',
                   'Cumulative allocated bytes are not resident memory or proof of a leak.',
                   'perf.8 used speed 2, unplugged, thermal 1-2 and ended interrupted; '
                   'perf.9 used speed 4, charging, thermal 1-3 and returned. '
                   'Initial world equality is not established. No paired speedup estimate.',
                   'No desktop timing is included in this phone summary.'],
    }
    destination = root / 'reverse/phone-performance-20261128/perf9-summary.json'
    destination.write_text(json.dumps(summary, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print(json.dumps({'sha256': digest, 'bytes': len(original), 'turnMs': report['turns'][0]['elapsedMs'],
                      'hostMs': summary['turnAggregate']['dispatchMs'],
                      'requests': len(turns), 'factions': len(factions),
                      'summary': str(destination)}, ensure_ascii=False))


if __name__ == '__main__':
    main()
