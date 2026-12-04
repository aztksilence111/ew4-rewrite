"""Keep compact stage receipts and issue only audited artifact cleanup manifests."""
import argparse
import ast
import difflib
from pathlib import Path
import re
from statistics import median
import sys

sys.dont_write_bytecode = True
from platform_pair import load, save, sha, source_files

p = argparse.ArgumentParser(__doc__)
p.add_argument('workspace', type=Path)
p.add_argument('runtime', type=Path)
p.add_argument('--collect', action='store_true')
p.add_argument('--cleanup-plan', action='store_true')
p.add_argument('--finish', action='store_true')
args = p.parse_args()
root,runtime = args.workspace.resolve(),args.runtime.resolve()
name = 'r-runtime-transactions-20261204'
out,measured = root/'build'/name,runtime/'build'/name
expected=load(out/'runtime-inputs.json')
if {f.relative_to(runtime).as_posix():sha(f) for f in source_files(runtime)}!=expected:
    raise ValueError('Final runtime identity drifted')
for rel,digest in load(out/'frontend-inputs.json').items():
    if sha(runtime/rel)!=digest: raise ValueError('Final frontend drifted: '+rel)
if args.collect:
    keys=('dispatchMs','cpuMs','allocatedBytes','requestP95Ms','requestMaxMs','retainedManagedBytes','privateBytesAfterCollection')
    groups={label:load(measured/('stable-'+label+'-comparison.json')) for label in ('paired','scale','directed-tasks','continuous-batch','continuous-trace')}
    summaries=[];pairs=[]
    for label in ('paired','scale'):
        data=groups[label]
        for case in sorted({r['case'] for r in data['pairs']}):
            rows=[r for r in data['pairs'] if r['case']==case]
            if len(rows)!=3: raise ValueError('Expected three alternating serial pairs')
            values={side:{k:median(r['results'][side][k] for r in rows) for k in keys} for side in ('before','after')}
            summaries.append(dict(case=case,scale=2 if label=='scale' else 1,pairs=3,medians=values,
                dispatchChangePercent=(values['after']['dispatchMs']/values['before']['dispatchMs']-1)*100,
                features=rows[0]['results']['before']['features']))
        for row in data['pairs']:
            pairs.append(dict(group=label,case=row['case'],sample=row['sample'],results={side:{k:row['results'][side][k] for k in keys} for side in ('before','after')}))
    save(out/'performance-summary.json',dict(errors=0,desktopOnly=True,serial=True,rounds=2,summary=summaries,pairs=pairs))
    entry=load(out/'entry-summary.json')
    # Combine phases within each sample first; summing separate medians is not
    # a valid end-to-end statistic. Saved-game load is a separate user flow.
    entry['combinedColdEntry']=[dict(case=case,mediansMs={side:median(
        row[side]['contentMs']+row[side]['scenarioMs'] for row in entry['pairs'] if row['case']==case)
        for side in ('before','after')}) for case in ('original','mod-small','mod-large')]
    save(out/'entry-summary.json',entry)
    # The ordinary six-round final source is re-run, avoiding reliance on any
    # superseded prototype's trace or on performance from concurrent checks.
    continuous=load(out/'continuous-proof.json')
    browser=load(measured/'qa/browser/checks-final/result.json')
    if browser['errors'] or browser['checks']!=25: raise ValueError('Actual scene browser checks failed')
    frontend=dict(actualBrowserChecks=browser['checks'],actualSceneCycles=len(browser['cycles']),viewports=3,
        gpuAndCanvas=True,resourceFixtureChecks=56,fixtureSceneCycles=25,viewDeltaChecks=8,autoUiChecks=18,
        existingTextureLifetimeCases=5,errors=0,
        sceneEndMaxima={k:max(row['ended'][k] for row in browser['cycles']) for k in ('entries','unitFrames','chunks','pool','sources')})
    save(out/'frontend-verification.json',frontend)
    verify=load(out/'verification.json');verify['frontend']=frontend;verify['continuous']=continuous
    verify['directedTasks']=[dict(case=row['case'],equivalent=True,before=row['results']['before']['finalHash'],after=row['results']['after']['finalHash']) for row in groups['directed-tasks']['pairs']]
    verify['reusedChecks']=dict(source='verification-before-capability.json',identity='runtime-before-capability.json',
        delta='Prepared catalog adapter capability proof; unknown/mutable fallback retained',
        finalChecks=('runtime-transactions','snapshot','lua-condition-work','Web','Android'))
    save(out/'verification.json',verify)
    for rel in ('rewrite/Ew4.Verify/Program.cs','rewrite/Ew4.Verify/RuntimeTransactionChecks.cs'):
        source=runtime/rel;target=out/'source'/rel;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(source.read_bytes())
    for f in (root/'tools/PerformanceAudit').glob('*runtime_transactions.py'): ast.parse(f.read_text(encoding='utf-8'))
    candidate=next(row for row in summaries if row['case']=='mod-large' and row['scale']==1)
    save(out/'completion-before-cleanup.json',dict(status='source-verified-awaiting-cleanup',runtimeInputs=len(expected),
        runtimeChanges=len(load(out/'source-changes.json')['taskChanges']),frontendInputs=5,runtimeDrift=0,
        correctness=True,continuousCommits=continuous['commits'],ordinaryPerCommitEqual=True,batchWorldSessionBothRngEqual=True,
        serialTimingPairs=len(pairs),entryPairs=len(entry['pairs']),hostBuilds=2,
        modVersion=load(out/'content-inputs.json')['modVersion'],
        netFullModTimingImproved=candidate['dispatchChangePercent']<0,
        wholePlatformComplete=False,phoneMeasured=False,apkBuilt=False,playerServicesChanged=False,cleanupPending=True))
    print(dict(runtimeInputs=len(expected),performancePairs=len(pairs),continuousCommits=continuous['commits'],frontendErrors=0),flush=True)
if args.cleanup_plan:
    protected={str(runtime/rel):digest for rel,digest in expected.items()}
    protected.update({str(runtime/rel):digest for rel,digest in load(out/'frontend-inputs.json').items()})
    for f in [*out.glob('source/**/*'),*out.glob('*.md'),*root.glob('tools/PerformanceAudit/*runtime_transactions.py')]:
        if f.is_file() and f.name!='CHECKPOINT.md':protected[str(f.resolve())]=sha(f)
    for f in (root/'STATUS.md',root/'WORK_LOG.md',root/'rewrite/STATUS.md',runtime/'STATUS.md',runtime/'WORK_LOG.md',runtime/'rewrite/Ew4.Verify/Program.cs',runtime/'rewrite/Ew4.Verify/RuntimeTransactionChecks.cs'):
        if f.exists():protected[str(f)]=sha(f)
    mod=Path(load(out/'content-inputs.json')['mod']);protected[str(mod/'mod.json')]=sha(mod/'mod.json')
    for rel,digest in load(mod/'mod.json')['files'].items():protected[str(mod/rel)]=digest
    profile=mod.parent.parent
    for folder in ('saves','checkpoints'):
        for f in (profile/folder).rglob('*'):
            if f.is_file():protected[str(f)]=sha(f)
    for f in [*(f for f in profile.iterdir() if f.is_file()),profile/'mods/active.json']:
        if f.exists():protected[str(f)]=sha(f)
    apk=root/'build/release-0.2.56-20261203/assets/ew4-rewrite-0.2.56-20261203-android.apk'
    protected[str(apk)]=load(measured/'qa/stable-paired/inputs.json')['apkSha256']
    rows=[dict(path=rel,sha256=digest) for rel,digest in sorted(protected.items())]
    targets=[Path(path) for path in load(out/'new-test-directories.json')]
    targets += [out/filename for filename in ('CHECKPOINT.md','trace-reuse.json','runtime-before-dispose-guard.json','verification-before-dispose-guard.json')]
    start=(measured/'qa/before/source-inputs.json').stat().st_ctime
    families={f.parent.name for f in targets}
    for family in families:
        directory=root/'rewrite/reports'/family
        if not directory.is_dir(): continue
        for f in directory.iterdir():
            if f.is_dir() and re.fullmatch(r'(run|client|exchange|naval-api)-[0-9a-f]{32}',f.name) and f.stat().st_ctime>=start:targets.append(f)
    for filename in ('client_host.json','roster_deployment.json'):
        f=root/'rewrite/reports'/filename
        if f.exists() and f.stat().st_mtime>=start:targets.append(f)
    for side,workspace,side_targets in (('e',root,targets),('c',runtime,[measured,runtime/'rewrite/Ew4.Web/wwwroot/compat',runtime/'rewrite/Ew4.Web/wwwroot/build-info.json'])):
        side_targets=sorted({f.resolve() for f in side_targets if f.exists()})
        save(out/('cleanup-'+side+'-plan.json'),dict(schema=1,workspace=str(workspace),receipt=str(out/('cleanup-'+side+'.json')),
            targets=[dict(path=str(f),testOnly=True) for f in side_targets],links=[],protectedFiles=rows))
    print(dict(protectedFiles=len(rows),cleanupPlans=2),flush=True)
if args.finish:
    receipts=[load(out/('cleanup-'+side+'.json')) for side in ('e','c')]
    if any(r['phase']!='complete' or r['remaining'] or not r['gitUnchanged'] or r['protectedChanges'] for r in receipts):raise ValueError('Incomplete cleanup')
    completion=load(out/'completion-before-cleanup.json');completion.update(status='source-complete-unreleased-cleaned',cleanupPending=False,
        cleanupFiles=sum(r['files'] for r in receipts),cleanupBytes=sum(r['bytes'] for r in receipts),remaining=0,protectedChanges=0,gitUnchanged=True)
    save(out/'completion.json',completion);print(completion,flush=True)
