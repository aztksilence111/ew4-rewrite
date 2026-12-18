"""Repair C16 opening content in an isolated stage copied from a current Mod."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import sys

ROOT = Path(__file__).resolve().parents[1]
LEGION = ROOT/'颓垣饿鸠/source/conquests/1916-legion'
sys.dont_write_bytecode = True
sys.path[:0] = [str(LEGION),str(ROOT/'tools'),str(ROOT/'颓垣饿鸠/tools')]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--base',type=Path,required=True)
    parser.add_argument('--work',type=Path,required=True)
    parser.add_argument('--resume',action='store_true',help='Continue an already copied stage')
    args = parser.parse_args()
    base,work = args.base.resolve(),args.work.resolve()
    if not work.is_relative_to(ROOT/'build') or work == base:
        raise ValueError('Use a separate project build directory')
    stage = work/'qa/stage'
    if stage.exists() and not args.resume:
        raise ValueError('Output stage already exists')
    manifest = json.loads((base/'mod.json').read_text('utf-8-sig'))
    for relative,digest in manifest['files'].items():
        if args.resume:
            break
        source,destination = base/relative,stage/relative
        if hashlib.sha256(source.read_bytes()).hexdigest() != digest:
            raise ValueError('Input content changed: '+relative)
        destination.parent.mkdir(parents=True,exist_ok=True)
        shutil.copyfile(source,destination)
    if not args.resume:
        shutil.copyfile(base/'mod.json',stage/'mod.json')
    from opening_armies import apply_stage
    from ai_groups import apply as apply_groups
    from reviewed_portraits import apply as apply_portraits
    apply_stage(work,'0.1.43-legion.23-content-repair')
    groups = apply_groups(stage)
    portraits = apply_portraits(stage)
    manifest = json.loads((stage/'mod.json').read_text('utf-8-sig'))
    manifest['files'] = {p.relative_to(stage).as_posix():hashlib.sha256(p.read_bytes()).hexdigest()
                         for p in sorted(stage.rglob('*')) if p.is_file() and p.name!='mod.json'}
    manifest.pop('logicRevision',None)
    (stage/'mod.json').write_text(json.dumps(manifest,ensure_ascii=False,indent=2)+'\n','utf-8')
    result = dict(base=str(base),stage=str(stage),version=manifest['version'],aiGroups=groups,portraits=portraits)
    (work/'repair.json').write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n','utf-8')
    print(json.dumps(dict(version=manifest['version'],files=len(manifest['files']),groups=groups,
                          sourcedPeople=portraits['sourcedPeople'],pending=portraits['pendingPlaceholders']),ensure_ascii=False))


if __name__=='__main__':
    main()
