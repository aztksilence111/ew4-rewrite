"""Collect functional acceptance and prepare audited cleanup; no deletion here."""
from pathlib import Path
import sys
sys.dont_write_bytecode = True
import shutil
from platform_pair import load, save, sha, source_files

root = Path('E:/Workplace/game/o4mod')
runtime = Path('C:/Users/WIN11/.codex/worktrees/r-performance-20261126/o4mod')
out = root / 'build/r-autobattle-territory-20261203'
qa = runtime / 'build/r-autobattle-territory-20261203/qa'
inputs = load(out / 'integration-runtime-inputs.json')
assert {p.relative_to(runtime).as_posix(): sha(p) for p in source_files(runtime)} == inputs
assert len(load(out / 'runtime-changes.json')) == 4
assert all(sha(runtime / name) == digest for name, digest in load(out / 'frontend-inputs.json').items())
host = qa / 'host/source'
assert all(sha(host / name) == digest for name, digest in inputs.items())
assert all(sha(host / name) == digest for name, digest in load(out / 'frontend-inputs.json').items())
builds = {}
for name in ('web', 'android'):
    text = (qa / f'host/{name}-build.log').read_text(encoding='utf-8-sig')
    assert '0 个错误' in text and '0 个警告' in text
    builds[name] = dict(success=True, release=True, target='Compile arm64' if name == 'android' else 'Build', tail=text.splitlines()[-5:])
save(out / 'host-builds.json', dict(errors=0, runtimeDrift=0, frontendDrift=0, builds=builds))
integrated = [load(qa / f'integrated-mod-{mode}/turn.json') for mode in ('ordinary', 'batch')]
same = ('Round', 'ActiveFaction', 'RandomState', 'AiRandomState', 'finalHash', 'sessionHash', 'features')
assert all(integrated[0][key] == integrated[1][key] for key in same)
assert load(qa / 'integrated-mod-ordinary/content-reads.json') == load(qa / 'integrated-mod-batch/content-reads.json')
save(out / 'integration-verification.json', dict(errors=0, ordinaryBatchEquivalent=True, fullRotations=1,
     worldHash=integrated[0]['finalHash'], sessionHash=integrated[0]['sessionHash'], RandomState=integrated[0]['RandomState'],
     AiRandomState=integrated[0]['AiRandomState'], contentReadsEqual=True, notPerformanceEvidence=True))
changed = [r['path'] for r in load(out / 'runtime-changes.json')]
assert all(sha(runtime / n) == sha(out / 'source' / n) for n in changed)
for n in ('rewrite/Ew4.Verify/AutoBattleChecks.cs', 'rewrite/Ew4.Verify/AlliedDistrictCaptureChecks.cs',
          'rewrite/Ew4.Verify/PlayerAiChecks.cs', 'rewrite/Ew4.Verify/Program.cs'):
    assert sha(runtime / n) == sha(out / 'source' / n)
protected = [dict(path=str(p), sha256=sha(p).upper()) for p in source_files(runtime)]
for project in ('Ew4.Verify', 'Ew4.Web'):
    folder = runtime / 'rewrite' / project
    files = folder.glob('*.cs') if project == 'Ew4.Verify' else folder.joinpath('wwwroot').glob('*')
    for p in files:
        if p.is_file() and p.suffix in ('.cs', '.js', '.css'):
            protected.append(dict(path=str(p), sha256=sha(p).upper()))
for name in ('tools/PerformanceAudit/NavigationRegression/Program.cs', 'tools/PerformanceAudit/verify_unplanned_auto.cjs',
             'tools/PerformanceAudit/summarize_perf15_feedback.py', 'tools/verify_auto_battle.cjs'):
    p = root / name
    protected.append(dict(path=str(p), sha256=sha(p).upper()))
report = root / 'reverse/phone-performance-20261203-perf15/inputs/ew4-r-performance-20261203-210607.json'
protected.append(dict(path=str(report), sha256=sha(report).upper()))
apk = root / 'build/tyej-perf15-20261203/欧陆战争4-颓垣饿鸠-性能测试-perf15.apk'
protected.append(dict(path=str(apk), sha256='342096A9067282EA975184EB9B4306D4A1B780E2BF026F9082D0D9D9EDE5D3EA'))
mod = root / '颓垣饿鸠/build/story-c15-native-preview/profile/mods/9c97ee22af37f618333541c079837eba8aabb7577184d0f6a263ea342bcde387'
manifest = load(mod / 'mod.json')
protected.extend(dict(path=str(mod / name), sha256=digest.upper()) for name, digest in manifest['files'].items())
protected.append(dict(path=str(mod / 'mod.json'), sha256=mod.name.upper()))
targets_e = [out / 'baseline', root / 'tools/PerformanceAudit/__pycache__']
for label, workspace, targets in [('e', root, targets_e), ('c', runtime, [runtime / 'build/r-autobattle-territory-20261203'])]:
    save(out / f'cleanup-{label}-plan.json', dict(schema=1, workspace=str(workspace), receipt=str(out / f'cleanup-{label}.json'),
         targets=[dict(path=str(p), testOnly=True) for p in targets if p.exists()], protectedFiles=protected))
save(out / 'completion-before-cleanup.json', dict(status='source-verified-awaiting-cleanup', errors=0, runtimeInputs=235,
     coreChanges=4, frontendChanges=3, runtimeDrift=0, frontendDrift=0, performanceImplementationChanged=False,
     fullModVersion=manifest['version'], unplannedOriginalAndModOrdinaryBatchEquivalent=True,
     apkBuilt=False, installed=False, playerServiceChanged=False, phoneExecution=False, cleanupPending=True))
print(dict(runtimeInputs=235, coreChanges=4, frontendChanges=3, hostBuilds=2, protectedFiles=len(protected), cleanupPlans=2))
