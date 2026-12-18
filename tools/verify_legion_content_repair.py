"""Check the actual repaired Mod against its installed content baseline."""
import ast
import hashlib
import json
from pathlib import Path
import struct
import sys
import xml.etree.ElementTree as ET
import numpy as np
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
sys.dont_write_bytecode = True
sys.path[:0] = [str(ROOT/'tools'),str(ROOT/'颓垣饿鸠/tools'),str(ROOT/'颓垣饿鸠/source/conquests/1916-legion')]
from ew4_formats import BattleFile, TerrainMap
from reviewed_portraits import reviewed, PENDING, avatar, resolve_records


def verify(work):
    read = lambda p: json.loads(p.read_text('utf-8-sig'))
    repair = read(work/'repair.json')
    stage,base = Path(repair['stage']),Path(repair['base'])
    checks = 0
    def check(ok,message):
        nonlocal checks
        checks += 1
        if not ok:
            raise AssertionError(message)
    before = BattleFile.from_bytes((base/'original/conquest16.btl').read_bytes())
    battle = BattleFile.from_bytes((stage/'original/conquest16.btl').read_bytes())
    rows = battle.sections['legions']
    ids = [rows[a+24:a+40].split(b'\0')[0].decode() for a in range(0,len(rows),180)]
    for key in before.sections:
        if key not in ('armies','legions'):
            check(before.sections[key]==battle.sections[key],'Unrelated BTL section changed: '+key)
    masked = bytearray(rows)
    offset = ids.index('c15ru')*180+16
    check(struct.unpack_from('<i',rows,offset)[0]==4,'Russia must use neutral camp')
    masked[offset:offset+4] = before.sections['legions'][offset:offset+4]
    check(bytes(masked)==before.sections['legions'],'Other legion data changed')
    old_units = {struct.unpack_from('<h',before.sections['armies'],a)[0]:before.sections['armies'][a:a+32]
                 for a in range(0,len(before.sections['armies']),32)}
    units = {struct.unpack_from('<h',battle.sections['armies'],a)[0]:battle.sections['armies'][a:a+32]
             for a in range(0,len(battle.sections['armies']),32)}
    check(len(units)*32==len(battle.sections['armies']),'Overlapping opening units')
    for cell,unit in old_units.items():
        check(cell in units,'Removed original garrison: '+str(cell))
        check(units[cell][16:18]==unit[16:18],'Changed original commander')
        check(units[cell][14:16]==unit[14:16] and units[cell][18:]==unit[18:], 'Changed original action/equipment state')
        if ids[battle.sections['ownership'][cell]] not in ('l16jin','l16gd'):
            check(units[cell]==unit,'Changed an unrelated original unit')
    terrain = TerrainMap.from_bytes((stage/'original/eastasia.bin').read_bytes())
    selected = read(stage/'rewrite/conquest-selection.json')['scenarios']['conquest16']
    full = []
    for country in selected:
        owner = ids.index(country)
        land = {c for c,o in enumerate(battle.sections['ownership']) if o==owner and terrain.cells[c].background_kind!=1}
        if land <= set(units):
            full.append(country)
    check(full==['l16cs'],'Another selectable faction has every land cell occupied')
    farms = {struct.unpack_from('<h',battle.sections['buildings'],a)[0]
             for a in range(0,len(battle.sections['buildings']),16) if battle.sections['buildings'][a+4]==4}
    check((set(old_units)&farms)<=set(units),'Original farm garrisons removed')
    check(not ((set(units)-set(old_units))&farms),'New garrison placed on a farm')
    for cell in set(units)-set(old_units):
        check(terrain.cells[cell].background_kind!=1,'New land unit deployed at sea')
    groups = read(stage/'rewrite/ai-groups.json')['scenarios']['conquest16']
    check(groups['c15ru']=='l16.neutral','Russia is in a military ally group')
    check({k for k,v in groups.items() if v=='l16.russian-allies'}=={'l16mn','l16hl','l16tv'},'Wrong pro-Russian membership')
    manifest = read(stage/'client/manifest.json')
    portrait_keys = set(reviewed())|set(PENDING)
    for atlas,size in [('commandermark',22),('commandermark_hd',44),('commanders2_hd',156)]:
        current = Image.open(stage/f'client/images/{atlas}.png').convert('RGBA')
        original = Image.open(base/f'client/images/{atlas}.png').convert('RGBA')
        mask = Image.new('1',current.size,1)
        draw = ImageDraw.Draw(mask)
        for key in portrait_keys:
            sprite = manifest['commanders'][key[2:]]+'.png'
            rect = manifest['atlases'][atlas][sprite]
            box = (rect['x'],rect['y'],rect['x']+rect['w'],rect['y']+rect['h'])
            expected = avatar(dict(key=key),size,ROOT)
            check(current.crop(box).tobytes()==expected.tobytes(),'Wrong atlas portrait: '+key+'/'+atlas)
            for name,r in manifest['atlases'][atlas].items():
                if all(r[k]==rect[k] for k in ('x','y','w','h')):
                    check(Image.open(stage/f'client/ui/{atlas}/{name}').convert('RGBA').tobytes()==expected.tobytes(),'Wrong portrait alias: '+name)
            draw.rectangle((box[0],box[1],box[2]-1,box[3]-1),fill=0)
        check(np.array_equal(np.asarray(current)[np.asarray(mask,dtype=bool)],
                             np.asarray(original)[np.asarray(mask,dtype=bool)]),'Unrelated atlas pixels changed')
    for record in resolve_records([dict(key=key,name=key,avatars={}) for key in portrait_keys]):
        check(record.get('sourceSHA256') is not None or record.get('style')=='anonymous-placeholder','Old unsourced asset passed build resolution')
    roster = {r['id']:r for r in read(stage/'legacy/commanders.json')['commanders']}
    xml = {int(r.get('id')):r for r in ET.parse(stage/'original/def_commander.xml').getroot()}
    meta = read(stage/'rewrite/portrait-preview-metagame.json')
    copies = meta.get('commanderOwnershipAliases',{})
    checked_copies = 0
    for copy,formal in copies.items():
        if copy in roster and copy!=formal:
            number = roster[copy]['legacy_id']
            check(roster[copy]['drawlots']==0 and xml[number].get('drawlots')=='0','Scenario copy entered academy: '+copy)
            checked_copies += 1
    from audit_game_text import audit as audit_text
    sys.path.insert(0,str(ROOT/'颓垣饿鸠/tools/C15Response'))
    from audit import audit as audit_provinces
    province = audit_provinces(stage)
    text = audit_text(stage)
    check(province['errors']==0,'Province-army handover gate failed')
    check(not text['errors'],'Actual package text gate failed')
    opening = read(work/'opening-armies.json')
    result = dict(checks=checks,errors=0,before=len(old_units),after=len(units),
                  originalFarmUnitsPreserved=len(set(old_units)&farms),scenarioCopies=checked_copies,
                  fullSelectableFactions=full,fortresses=sum(r['fortresses'] for r in opening['factions']),
                  focused=[{k:r[k] for k in ('country','before','after','fortresses','emptyLandCells')}
                           for r in opening['factions'] if r['country'] in ('l16jin','l16gd')],
                  sourcedPortraits=37,pendingPlaceholders=list(PENDING),provinceGate=province,
                  textChecks=text['checks'])
    (work/'verification.json').write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n','utf-8')
    print(json.dumps({k:v for k,v in result.items() if k!='provinceGate'},ensure_ascii=False))


if __name__=='__main__':
    verify(Path(sys.argv[1]))
