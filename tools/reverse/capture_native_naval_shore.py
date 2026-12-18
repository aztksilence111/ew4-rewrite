"""Probe original 50900/5335c shoreline handling without a graphics device."""
import json,sys,struct
from pathlib import Path
from validate_native_rules import NativeProbe,SCRATCH
from unicorn import arm64_const as regs

def main():
    p=NativeProbe();unit=SCRATCH;definition=SCRATCH+0x1000;motion=SCRATCH+0x2000;animation=SCRATCH+0x3000
    p.write(unit+8,'Q',definition);p.write(definition+0xc,'i',3) # native naval category
    p.write(unit+0x78,'Q',motion);p.write(motion+8,'3f',1,0,0)
    p.write(unit+0x80,'Q',animation);p.write(unit+0x50,'f',1);p.write(unit+0xd8,'f',1)
    scale=p.read(0x220e90,'Q')[0];p.write(scale,'f',1)
    submissions=[]
    p.hook(0xabad8,lambda anim,matrix,*_:submissions.append(dict(animation=anim,transform=list(p.read(matrix,'6f')))) or 0)
    p.hook(0x532e8,lambda *_:0);p.hook(0x60958,lambda *_:0)
    cases=[]
    for sea in (0,1):
        submissions.clear()
        p.cpu.reg_write(regs.UC_ARM64_REG_S0,struct.unpack('<I',struct.pack('<f',320))[0])
        p.cpu.reg_write(regs.UC_ARM64_REG_S1,struct.unpack('<I',struct.pack('<f',540))[0])
        p.call(0x5335c,unit,sea)
        assert len(submissions)==1
        cases.append(dict(sea=sea,draw=submissions[0]))
    assert cases[0]['draw']==cases[1]['draw']
    result=dict(checks=3,errors=0,functions=['50900','5335c'],cases=cases,
        conclusion='Native naval sprites use an intact animation transform. Sea flag selects transports only for non-naval units; no shoreline polygon or mask is passed to the ship draw.',
        scope='Original ARM64 isolated draw submissions plus decompiled call chain; not a full original-game screenshot or Android device test.')
    if len(sys.argv)>1:Path(sys.argv[1]).write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n','utf-8')
    print(json.dumps(result))
if __name__=='__main__':main()
