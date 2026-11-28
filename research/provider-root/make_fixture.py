"""Synthetic identity and TickData; real captured public target context.
CI only, never a provider-issued identity or a submitted job."""
import json,struct,sys,pathlib
from Crypto.Hash import KangarooTwelve
def k12(b):return KangarooTwelve.new(data=b).read(32)
def identity(key):
    out=[]
    for i in range(4):
        n=int.from_bytes(key[8*i:8*i+8],"little")
        for _ in range(14):out.append(chr(65+n%26));n//=26
    n=int.from_bytes(k12(key)[:3],"little")&0x3ffff
    for _ in range(4):out.append(chr(65+n%26));n//=26
    return "".join(out).encode()
c=json.loads(pathlib.Path(sys.argv[1]).read_text())
epoch,anchor,limit=c["epoch"],c["anchor"],c["shift_limit"]
seed,topo,dh=(bytes.fromhex(c[k]) for k in ("spectrum_digest","topology_hash","first_frame_k12"))
targets=bytes.fromhex(c["targets"])
tickdata=struct.pack("<HHI",1,epoch,anchor)+bytes(139376-8)
ad=k12(struct.pack("<I",anchor)+k12(tickdata))
ec=seed+topo+dh+struct.pack("<IIIIIHH",c["threshold"],15000,0,1,0,epoch,0)
ti=struct.pack("<HHIHHI",1,epoch,anchor+1,0,0,anchor-1)
task=struct.pack("<IIHBBII",anchor+1,anchor,epoch,1,0,c["base_hour"],limit)+targets
out=b"HSROOT01"+identity(bytes(range(1,33)))+struct.pack("<II",anchor,c["threshold"])+seed+ad+topo+dh+ec+tickdata+ti+task
pathlib.Path("root-fixture.bin").write_bytes(out)
bad=bytearray(out);bad[8+60+8+32]^=1
pathlib.Path("root-bad.bin").write_bytes(bad)
