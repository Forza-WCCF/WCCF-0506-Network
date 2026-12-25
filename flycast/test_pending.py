"""Compile the scheduler fragments from two trusted Flycast source files."""
from pathlib import Path
import subprocess
import sys
import tempfile

before, after = map(Path, sys.argv[1:])
for source, expected in [(before, 1), (after, 0)]:
 s=source.read_text().split('int NetDimm::schedCallback()')[1]
 queue=s.split('fd_set readFds')[0]
 idle=s.split('return isBusy() ? POLL_CYCLES : SH4_MAIN_CLOCK;')[1].split('// regularly peek')[0]
 code="""
#define NOTICE_LOG(...)
enum {ControlRead,Reboot,holly_EXP_PCI=8,POLL_CYCLES=1,SH4_MAIN_CLOCK=120};
using u32=unsigned;
struct {int n=2; bool empty(){return !n;} int pop(){--n;return ControlRead;} void clear(){n=0;}} serverQueue;
struct {void requestReset(){}} emu;
int SB_ISTEXT=8, dimm_command=123,dimm_offsetl=5,dimm_parameterl=6,dimm_parameterh=7;
char dimm_data[0x10021]; int dimm_data_size=sizeof(dimm_data);
bool wccf=true;
void asic_RaiseInterrupt(int i){SB_ISTEXT|=i;}
int tick()"""+queue+"if(false){"+idle+"""
return SH4_MAIN_CLOCK;
}
int main(){
 if(tick()!=1 || dimm_command!=123 || serverQueue.n!=2 || dimm_parameterh!=7) return 1;
 SB_ISTEXT=0;
 if(tick()!=1 || dimm_command!=0x8200 || serverQueue.n!=1) return 2;
 SB_ISTEXT=0;
 if(tick()!=1 || serverQueue.n!=0) return 3;
 wccf=false;
 if(tick()!=120) return 4;
}
"""
 with tempfile.TemporaryDirectory() as td:
  exe=td+'/sim'
  subprocess.run(['g++','-x','c++','-','-o',exe],input=code,text=True,check=True)
  rc=subprocess.run([exe]).returncode
  print(source,rc)
  assert rc==expected
