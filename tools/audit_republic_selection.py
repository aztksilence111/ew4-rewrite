"""Audit actual installed Republic selection poses, independently of old labels."""
import ast,csv,hashlib,json,sys,urllib.request
from collections import Counter
from pathlib import Path
from zipfile import ZipFile
import numpy as np
from PIL import Image,ImageDraw,ImageFont

sys.dont_write_bytecode=True
ROOT=Path(__file__).resolve().parents[1]
ART=ROOT/'颓垣饿鸠/art/units'
OUT=ART/'animation-v12'
sys.path.insert(0,str(ART/'animation-v10'))
from diagnose import library,review

def read(p):return json.loads(p.read_text('utf-8-sig'))
def sha(b):return hashlib.sha256(b).hexdigest()
def http(p):
    with urllib.request.urlopen('http://127.0.0.1:56180/'+p,timeout=30)as r:return json.load(r)

def main():
    mods=http('api/mods');active=next(m for m in mods['mods']if m['key']==mods['active'])
    assert active['version']=='0.1.34','Audit baseline must be the reported 0.1.34'
    package=ART/'animation-v11/tuiyuan-ejiu-models-v0134-preview.ew4mod'
    installed=ROOT/'颓垣饿鸠/build/story-c15-native-preview/profile/mods'/active['key']
    new={r['key']for r in read(ART/'animation-v9/manifest.json')['records']}
    rows=[];matches=0
    with ZipFile(package)as z:
      for f in sorted((ART/'animation-v8/records').glob('*.json')):
        r=read(f);name=r['library'];lib=library(z,name);size=lib.crops['body.png'].size
        for member in ['client/animations/'+name+'.json','client/images/'+lib.data['atlas']['textures'][0]['name']]:
            assert sha(z.read(member))==sha((installed/member).read_bytes()),member
            matches+=1
        # Audit the actor independently of the newly pinned contact shadow.
        lib.crops={k:v for k,v in lib.crops.items()if 'ground'not in k and 'shadow'not in k}
        def pixels(action,t):return np.asarray(review.render.pose(lib,action,t,(0,0,*size)))
        ready=pixels('ready',0);selected=pixels('selected',0)
        frames=[pixels('select',t)for t in range(lib.by_name['select']['duration'])]
        hashes=[sha(a.tobytes())for a in frames];method=r['selection']['method']
        group='recent_three_pose_round_trip'if r['key']in new else 'existing_mechanism_round_trip'if 'mechanism_check'in method or 'pressure_check'in method else 'other_selection'
        # Ignore invisible RGB: compare premultiplied colors and coverage.
        def changed(a,b):
            x=a.astype(np.int32);y=b.astype(np.int32)
            return int(np.count_nonzero((np.abs(x[:,:,3]-y[:,:,3])>8)|np.any(np.abs(x[:,:,:3]*x[:,:,3:4]-y[:,:,:3]*y[:,:,3:4])>2040,axis=2)))
        rows.append({'key':r['key'],'name':r['name'],'kind':r['kind'],'library':name,'group':group,'recordedMethod':method,'recordedAction':r['selection']['action'],'duration':len(frames),'fps':lib.data['fps'],'seconds':round(len(frames)/lib.data['fps'],3),'uniqueRenderedPoses':len(set(hashes)),'startEndSame':hashes[0]==hashes[-1],'selectedSameAsReady':changed(ready,selected)==0,'selectedDifferencePixels':changed(ready,selected),'maxExcursionPixels':max(changed(ready,a)for a in frames),'recordedUniquePoses':r['selection'].get('unique_body_frames'),'selectedLoop':r['selection'].get('selectedLoop',False),'nativeReference':r.get('revision0131',{}).get('source'),'completenessAccepted':False})
      lib=library(z,'mg8_unit_railway_artillery');size=lib.crops['body.png'].size
      samples=[('ready',0),('select',8),('select',12),('selected',0),('attack',4),('attack',8),('attack',12),('attack',17)]
      board=Image.new('RGB',(size[0]*4*3,(size[1]*3+24)*2),'#b9bea7');d=ImageDraw.Draw(board)
      for j,(action,t)in enumerate(samples):
          im=review.render.pose(lib,action,t,(0,0,*size)).resize((size[0]*3,size[1]*3))
          x,y=j%4*size[0]*3,j//4*(size[1]*3+24);board.paste(im,(x,y+24),im);d.text((x+4,y+4),action+' '+str(t),fill='black')
      (OUT/'preview').mkdir(parents=True,exist_ok=True);board.save(OUT/'preview/railway-current.png')
    groups=dict(Counter(r['group']for r in rows));kinds={g:dict(Counter(r['kind']for r in rows if r['group']==g))for g in groups}
    result={'baseline':{'active':active['key'],'version':active['version'],'packageSha256':sha(package.read_bytes())},'models':len(rows),'installedResourceMatches':matches,'groups':groups,'kinds':kinds,'rows':rows,'limits':['Round trips describe observed content; source-native static preparation is not automatically a missing animation.','Existing mechanism checks are not full original preparation/aiming graphs.','Other selection does not mean original fidelity or user visual acceptance.','No activation, battle mutation, generation or save writes.'],'errors':0}
    OUT.mkdir(exist_ok=True);(OUT/'selection-audit.json').write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n','utf-8')
    with (OUT/'selection-audit.csv').open('w',encoding='utf-8-sig',newline='')as h:
        writer=csv.DictWriter(h,fieldnames=list(rows[0]));writer.writeheader();writer.writerows(rows)
    text=['# 民国兵模点选动作重新清点','','检查的是56180实际安装的0.1.34，而非R版或旧源目录。299库／598安装资源摘要吻合，逐帧检查选择过程与保持姿态。旧记录的“完整”“approved”不作为本次合格依据。','','## 本轮退化的10类','','0.1.33为避免跳变，将原7—8个准备姿态替换为战斗帧0→1→2→1→0；每姿态3帧，共15帧（0.625秒），最后回原位，取消仅1帧。0.1.34只改大刀其中一张图，保留了这个简化逻辑。这不是用户要求的原版式准备／保持／取消。','']
    def table(group):
        subset=[r for r in rows if r['group']==group]
        text.extend(['| 兵种／部件 | 实际帧数 | 不同画面 | 保持与待机相同 | 标识 |','| --- | ---: | ---: | --- | --- |'])
        text.extend('| '+r['name']+' | '+str(r['duration'])+' | '+str(r['uniqueRenderedPoses'])+' | '+('是'if r['selectedSameAsReady']else'否')+' | `'+r['key']+'` |'for r in subset)
    table('recent_three_pose_round_trip')
    text.extend(['','## 较早就使用短程机构试动的42项','','这些只做炮管、炮闩等短行程试动后复位，其中7项从大鏖战攻击机构抽帧，另外35项按原位图像素制作炮轴运动。不能称为完整沿用原版准备动作，也不能仅凭结束姿态一致判定所有原版机械兵模都应有抬炮动作。',''])
    table('existing_mechanism_round_trip')
    other=[r for r in rows if r['group']=='other_selection']
    text.extend(['','## 其余范围','','另247项没有命中上述两类，不等于247项已通过原版视觉验收。原生火箭抬架／取消收架、人形举枪准备、单次装填、航空发动机和甲板滑行需按实际职责分别核对，不能为了统一而全部改成往返晃动。186军服本次按点选动作检查，不把尚未补齐的攻击动作混入点选计数。','', '铁道炮同时属于上述既有短机构类，且用户报告活动残留仍在；本次保存了实际帧板 [[preview/railway-current.png]]，残留未被此前“62库已清理”的结论覆盖。','', '逐项实际帧数、画面数、位移像素及分类见 [[selection-audit.csv]]／[[selection-audit.json]]。本清点不改试玩、不生成新图、不改玩家档。','#兵模 #动画 #民国Mod'])
    (OUT/'SELECTION_AUDIT.md').write_text('\n'.join(text)+'\n','utf-8')
    ast.parse(Path(__file__).read_text('utf-8'))
    print(json.dumps({'models':len(rows),'installedResourceMatches':matches,'groups':groups,'kinds':kinds,'otherRoundTrips':[r['key']for r in other if r['startEndSame']and r['selectedSameAsReady']],'errors':0},ensure_ascii=True))

if __name__=='__main__':main()
