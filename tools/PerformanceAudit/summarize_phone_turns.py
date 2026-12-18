"""Archive and summarize a phone report; never execute text contained in it."""
import argparse
from collections import Counter, defaultdict
import hashlib
import json
from pathlib import Path
from statistics import median


def aggregate(rows):
    phases, counts, runtime = Counter(), Counter(), Counter()
    for r in rows:
        phases.update({k:v for k,v in r.get('backendMs', {}).items() if not k.endswith('.max')})
        counts.update(r.get('backendCounts', {}))
        runtime.update({k:v for k,v in r.get('backendRuntime', {}).items() if k in
            ('allocatedThreadBytes','processCpuMs','gc0','gc1','gc2') and isinstance(v,(int,float))})
    return dict(requests=len(rows), dispatchMs=sum(r.get('dispatchMs',0) for r in rows),
        stagesSumMs={k:sum(r.get('stages',{}).get(k,0) for r in rows) for k in ('responseHeaders','responseParsed','completed')},
        phasesMsNestedDoNotAdd=dict(phases), counts=dict(counts), runtimeCumulative=dict(runtime),
        maxDispatchMs=max((r.get('dispatchMs',0) for r in rows), default=0),
        responseBytes=sum(r.get('backendRuntime',{}).get('responseBytes',0) or 0 for r in rows),
        statuses=dict(Counter(r.get('status') for r in rows)))


def main():
    p=argparse.ArgumentParser(__doc__)
    p.add_argument('source',type=Path)
    p.add_argument('output',type=Path)
    a=p.parse_args()
    raw=a.source.read_bytes(); d=json.loads(raw.decode('utf-8-sig'))
    assert d['schema']==1 and d['metricsVersion']==2
    a.output.mkdir(parents=True,exist_ok=True)
    dest=a.output/'inputs'/a.source.name
    dest.parent.mkdir(exist_ok=True)
    if dest.exists(): assert dest.read_bytes()==raw
    else: dest.write_bytes(raw)
    assert len({r['id'] for r in d['turnRequests']})==len(d['turnRequests']), 'Duplicate turn IDs'
    # The general request buffer can still contain complete records after the
    # reserved turn buffer fills. Merge by ID, never add the overlapping totals.
    merged={r['id']:r for r in d.get('requests',[]) if r.get('route')=='action' and r.get('op') in ('end','ai','ai_batch')}
    general_ids=set(merged)
    for r in d['turnRequests']:
        if r['id'] in merged:
            other=merged[r['id']]
            assert (r['op'],r['context'],r.get('dispatchMs'))==(other['op'],other['context'],other.get('dispatchMs')), 'Turn/request record mismatch'
        merged[r['id']]=r
    turn_rows=sorted(merged.values(),key=lambda r:r['id'])
    byRound=defaultdict(list)
    for r in turn_rows: byRound[r['context']['round']].append(r)
    rounds=[]
    for n,rs in sorted(byRound.items()):
        factions=defaultdict(list)
        for r in rs: factions[r['context'].get('activeFaction','unknown')].append(r)
        rounds.append(dict(round=n,**aggregate(rs),first=rs[0]['context'],last=rs[-1].get('progressAfter'),
            factions=[dict(faction=f,firstId=rows[0]['id'],lastId=rows[-1]['id'],**aggregate(rows)) for f,rows in factions.items()],
            slowest=[r for r in sorted(rs,key=lambda v:v.get('dispatchMs',0),reverse=True)[:5]]))
    result=dict(source=str(a.source.resolve()),bytes=len(raw),sha256=hashlib.sha256(raw).hexdigest(),
        archivedOriginal=str(dest.resolve()),device=d['device'],build=d['version'],startedAt=d['startedAt'],
        endedBecause=d['endedBecause'],turns=d['turns'],rounds=rounds,
        total=aggregate(turn_rows),dropped={k:v for k,v in d.items() if k.startswith('dropped')},
        collection=dict(reservedTurnRecords=len(d['turnRequests']),mergedTurnRecords=len(turn_rows),
            recoveredFromGeneral=len(general_ids-set(r['id'] for r in d['turnRequests'])),
            usesOverlappingRecordsOnlyOnce=True),
        deviceSamples=d['deviceSamples'],frameGaps=d['frameGaps'],longTasks=d['longTasks'],
        actions={op:dict(count=len(rows),medianDispatchMs=median(r['dispatchMs'] for r in rows if 'dispatchMs' in r))
            for op in {r['op'] for r in d['actions']}
            if (rows:=[r for r in d['actions'] if r['op']==op and 'dispatchMs' in r])},
        limits=['Nested phases must not be added','Allocated bytes are cumulative, not resident memory',
            'Turn totals merge reserved/general records by ID; buffer drops are reported even when recovered',
            'No matched initial world/RNG with previous phone reports; no controlled speedup percentage'])
    (a.output/'summary.json').write_text(json.dumps(result,ensure_ascii=True,indent=2)+'\n',encoding='utf-8')
    print(json.dumps(dict(sha256=result['sha256'],turns=d['turns'],rounds=[dict(round=r['round'],
        requests=r['requests'],hostMs=r['dispatchMs'],parseCompletedSum=r['stagesSumMs']['completed'],
        responseMiB=r['responseBytes']/1048576,phases=r['phasesMsNestedDoNotAdd'],counts=r['counts'],runtime=r['runtimeCumulative'])
        for r in rounds]),ensure_ascii=True))


if __name__=='__main__': main()
