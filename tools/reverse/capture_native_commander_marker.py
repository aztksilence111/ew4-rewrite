"""Original ARM64 portrait submissions, independent from the Web renderer."""
import json,struct,sys
from pathlib import Path
from validate_native_rules import NativeProbe,SCRATCH
from unicorn import arm64_const as r
def main():
 p=NativeProbe();resources=SCRATCH;entry=SCRATCH+0x1000;board=SCRATCH+0x2000;portrait=SCRATCH+0x3000;draws=[]
 empty=p.read(0x220a18,'Q')[0]+0x18
 def string(dest,*args):p.write(dest,'Q',empty);return dest
 def capture(sprite,*args):
  f=lambda register:struct.unpack('<f',struct.pack('<I',p.cpu.reg_read(register)))[0]
  draws.append(dict(sprite='board' if sprite==board else 'portrait',x=f(r.UC_ARM64_REG_S0),y=f(r.UC_ARM64_REG_S1)));return 0
 p.write(resources+0x3e8,'Q',board);p.write(entry+0x28,'Q',portrait)
 p.hook(0x170f30,string);p.hook(0x62b98,lambda *args:entry);p.hook(0xc4968,lambda *args:0);p.hook(0xc31c8,capture)
 for register,value in [(r.UC_ARM64_REG_S0,320),(r.UC_ARM64_REG_S1,540-13),(r.UC_ARM64_REG_S2,1)]:p.cpu.reg_write(register,struct.unpack('<I',struct.pack('<f',value))[0])
 p.call(0x641bc,resources,SCRATCH+0x4000,0)
 assert draws==[dict(sprite='board',x=320.,y=527.),dict(sprite='portrait',x=320.,y=504.)],draws
 result=dict(checks=2,errors=0,caller='941xx at 942b0-942c4 subtracts 13 from unit y',function='641bc',draws=draws,scope='Original ARM64 isolated submissions; no Android device screenshot claimed')
 if len(sys.argv)>1:Path(sys.argv[1]).write_text(json.dumps(result,indent=2)+'\n','utf-8')
 print(json.dumps(result))
if __name__=='__main__':main()
