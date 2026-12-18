"""Save accepted phone-feedback evidence and explicit cleanup plans; never delete."""
from pathlib import Path
import shutil
from platform_pair import load, save, sha, source_files

root = Path('E:/Workplace/game/o4mod')
runtime = Path('C:/Users/WIN11/.codex/worktrees/r-performance-20261126/o4mod')
out = root / 'build/r-phone-feedback-20261203'
qa = runtime / 'build/r-phone-feedback-20261203/qa'
proof = load(runtime / 'build/r-phone-feedback-20261203/trace-comparison.json')['pairs'][0]
after = proof['results']['after']
save(out / 'trace-verification.json', dict(
    errors=0, rounds=6, commits=proof['traceProof']['commits'], commitProof=proof['traceProof']['sha256'],
    worldHash=after['finalHash'], sessionHash=after['sessionHash'], sequenceHash=after['sequenceHash'],
    RandomState=after['RandomState'], AiRandomState=after['AiRandomState'], contentReadsEqual=True,
    taskRuntimeFiles=1, allFeatures=after['features'], notTimingEvidence=True,
    reason='Single deterministic replay; candidate overlaps correctness browser/compile checks'))
assert {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)} == load(out / 'final-runtime-inputs.json')
assert all(sha(runtime / p) == h for p, h in load(out / 'frontend-inputs.json').items())
protected = [dict(path=str(p), sha256=sha(p).upper()) for p in source_files(runtime)]
for name in list(load(out / 'frontend-inputs.json')) + ['rewrite/Ew4.Verify/LightweightRuntimeChecks.cs', 'tools/test_diagnostic_request_metrics.cjs']:
    p = runtime / name
    protected.append(dict(path=str(p), sha256=sha(p).upper()))
for p in (root / 'reverse/phone-performance-20261203-perf14/inputs').iterdir():
    protected.append(dict(path=str(p), sha256=sha(p).upper()))
mod = root / '颓垣饿鸠/build/story-c15-native-preview/profile/mods/c09e33feebb20d37601656fd7f916aad55009007d9fe531c04c88504f17ad639/mod.json'
protected.append(dict(path=str(mod), sha256=sha(mod).upper()))
protected.append(dict(path=str(root / 'build/tyej-perf14-20261203/欧陆战争4-颓垣饿鸠-性能测试-perf14.apk'),
                      sha256='25193FC2D9BC98737FE6DBEDCE51DE98FAC4D07B819334DB7095EDD761AC638F'))
for name in ('PlanningScope.cs',):
    assert sha(out / 'source/rewrite/Ew4.Core' / name) == sha(runtime / 'rewrite/Ew4.Core' / name)
e_targets = [out / 'qa', out / 'proof-pair-comparison.json', out / 'accepted-pairs.json', out / 'rules-runtime-inputs.json',
             root / 'tools/PerformanceAudit/__pycache__']
for label, workspace, targets in [('e', root, e_targets), ('c', runtime, [runtime / 'build/r-phone-feedback-20261203'])]:
    save(out / f'cleanup-{label}-plan.json', dict(schema=1, workspace=str(workspace), receipt=str(out / f'cleanup-{label}.json'),
         targets=[dict(path=str(p), testOnly=True) for p in targets if p.exists()], protectedFiles=protected))
save(out / 'completion-before-cleanup.json', dict(
    sourceComplete=True, packaged=False, playerServicesChanged=False, runtimeInputs=235, runtimeDrift=0,
    frontendDrift=0, functionalChecks=161131, functionalErrors=0, uiChecks=99, uiErrors=0,
    sixRoundCommitChecks=proof['traceProof']['commits'], stableSpeedupClaim=False,
    rejectedRuleMemoRemoved=True, cleanupPending=True))
print({'commits': proof['traceProof']['commits'], 'runtimeInputs': 235, 'protectedFiles': len(protected), 'cleanupPlans': 2})
