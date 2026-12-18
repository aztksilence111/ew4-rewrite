"""Summarize actual player actions and merged turn records without executing report text."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
from statistics import median
from summarize_phone_turns import aggregate

def main():
    p=argparse.ArgumentParser(__doc__);p.add_argument('source',type=Path);p.add_argument('output',type=Path);a=p.parse_args()
    raw=a.source.read_bytes();d=json.loads(raw.decode('utf-8-sig'));a.output.mkdir(parents=True,exist_ok=True)
    by_id={r['id']:r for r in d['requests']}
    for row in d['turnRequests']:by_id.setdefault(row['id'],row)
    attacks=[r for r in d['actions'] if r['op']=='attack' and r.get('status')=='complete']
    groups=[]
    phases=('lua.execute','lua.newScript','lua.context','lua.load','lua.initialize','lua.run','world.validate','view','serialize')
    for n in sorted({r['context']['round'] for r in attacks}):
        rows=[r for r in attacks if r['context']['round']==n]
        groups.append(dict(round=n,retainedActions=len(rows),medianHostMs=median(r['dispatchMs'] for r in rows),
            medianStagesMs={k:median(r['stages'][k] for r in rows if k in r['stages']) for k in
                ('responseHeaders','responseApplied','presentationAssetsReady','attackQueued','attackAnimationSubmitted','firstShotSubmitted','completed')},
            phasesMedianNestedDoNotAdd={k:median(r.get('backendMs',{}).get(k,0) for r in rows) for k in phases},
            medianAllocatedBytes=median(r['backendRuntime']['allocatedThreadBytes'] for r in rows),
            medianLuaExecutions=median(r.get('backendCounts',{}).get('lua.execute.calls',0) for r in rows)))
    request_attacks=[r for r in d['requests'] if r['op']=='attack']
    turns=[]
    for turn in d['turns']:
        n=turn['round'];rows=[r for r in by_id.values() if r.get('route')=='action' and r.get('op') in ('end','ai','ai_batch') and r['context']['round']==n]
        rows.sort(key=lambda r:r['id']);total=aggregate(rows)
        assert rows and rows[-1].get('progressAfter',{}).get('round')==n+1,'Incomplete merged turn'
        turns.append(dict(round=n,elapsedMs=turn['elapsedMs'],**total,
            returned=rows[-1]['progressAfter'],recoveredGeneralRecords=sum(r['id'] not in {v['id'] for v in d['turnRequests']} for r in rows)))
    samples=d['deviceSamples'];transitions=[];previous=None
    for row in samples:
        if row.get('thermalStatus')!=previous:
            transitions.append({k:row.get(k) for k in ('elapsedMs','thermalStatus','batteryTemperatureC','plugged')});previous=row.get('thermalStatus')
    result=dict(source=str(a.source.resolve()),bytes=len(raw),sha256=hashlib.sha256(raw).hexdigest(),
        deviceVersion=d['device']['version'],applicationId=d['device']['applicationId'],build=d['version'],
        attacksByRound=groups,allRetainedAttackActions=attacks,lateAttackRequests=request_attacks,turns=turns,
        thermalTransitions=transitions,dropped={k:v for k,v in d.items() if k.startswith('dropped')},
        longTasks=d['longTasks'],frameGaps=d['frameGaps'],
        limits=['Actions buffer is bounded; retained attacks are not all user attack attempts',
            'Turn/general buffers overlap; merge by ID, never add their totals',
            'Phase durations are nested; do not add them',
            'Configured animation windup is not backend waiting or proof of a renderer stall',
            'No verified same initial world/RNG as earlier phone reports; no controlled percentage'])
    (a.output/'actions-summary.json').write_text(json.dumps(result,ensure_ascii=True,indent=2)+'\n',encoding='utf-8')
    print(json.dumps(dict(sha256=result['sha256'],turns=[dict(round=t['round'],elapsedMs=t['elapsedMs'],hostMs=t['dispatchMs']) for t in turns],
        attackRounds=[{k:g[k] for k in ('round','retainedActions','medianHostMs','medianAllocatedBytes','medianLuaExecutions')} for g in groups],
        recoveredTurnRecords=sum(t['recoveredGeneralRecords'] for t in turns),thermalTransitions=transitions),ensure_ascii=True))

if __name__=='__main__':main()
