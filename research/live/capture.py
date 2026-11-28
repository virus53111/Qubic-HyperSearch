"""Read-only public Qubic task capture. No identity, signing, deposits or submissions."""
import argparse, json, socket, struct, time, secrets, pathlib, ipaddress
from Crypto.Hash import KangarooTwelve

def k12(b):
    return KangarooTwelve.new(data=b).read(32)

def recv_exact(sock, n, deadline):
    out = bytearray()
    while len(out) < n:
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            raise TimeoutError("response deadline")
        sock.settimeout(remaining)
        part = sock.recv(n-len(out))
        if not part:
            raise EOFError("connection closed")
        out.extend(part)
    return bytes(out)

def ask(sock, request, response, data=b"", cap=1024, timeout=5):
    tag = secrets.randbelow(0xffffffff)+1
    sock.sendall((8+len(data)).to_bytes(3,"little")+bytes([request])+struct.pack("<I",tag)+data)
    deadline=time.monotonic()+timeout
    total=0
    while total<16*1024*1024:
        h=recv_exact(sock,8,deadline)
        size=int.from_bytes(h[:3],"little")
        if not 8<=size<=4*1024*1024:
            raise ValueError("invalid frame length")
        raw=recv_exact(sock,size-8,deadline)
        total+=size
        # Response must echo request correlation ID.
        if int.from_bytes(h[4:],"little")!=tag:
            continue
        if h[3]==35 and not raw:
            raise ValueError("end response without requested payload")
        if h[3]==response:
            if len(raw)>cap:
                raise ValueError("oversized response")
            return raw
    raise ValueError("response byte budget exceeded")

def capture(host,port):
    ip=ipaddress.ip_address(host)
    if not ip.is_global: raise ValueError("public node address required")
    with socket.create_connection((host,port),timeout=4) as sock:
        tick=ask(sock,27,28,cap=16)
        duration,epoch,now,aligned,misaligned,initial=struct.unpack("<HHIHHI",tick)
        context=ask(sock,76,77,cap=120)
        if len(context)!=120: raise ValueError("epoch context length")
        threshold,freshness,count,free,children,ctx_epoch,pad=struct.unpack_from("<IIIIIHH",context,96)
        if epoch!=ctx_epoch or now<=initial+1 or not 0<threshold<8760: raise ValueError("epoch context mismatch")
        anchor=now-1
        data=ask(sock,80,81,struct.pack("<I",anchor),cap=8948)
        if len(data)<20: raise ValueError("short task header")
        tick,echo,ep,valid,res,base,limit=struct.unpack_from("<IIHBBII",data)
        targets=data[20:]
        if not valid or echo!=anchor or ep!=epoch or tick<anchor or limit>168 or len(targets)!=8760+limit or any(x>1 for x in targets):
            raise ValueError("invalid task snapshot")
        if k12(targets[:8760])!=context[64:96]: raise ValueError("first window K12 mismatch")
        return {"epoch":epoch,"anchor":anchor,"shift_limit":limit,"threshold":threshold,"base_hour":base,
                "spectrum_digest":context[:32].hex(),"first_frame_k12":context[64:96].hex(),
                "targets":targets.hex(),"peer":host,"captured_unix":int(time.time())}

def main():
    p=argparse.ArgumentParser()
    p.add_argument("--peer",action="append",required=True)
    p.add_argument("--out",required=True)
    a=p.parse_args()
    for host in a.peer[:5]:
        try:
            row=capture(host,21841)
            path=pathlib.Path(a.out)
            path.mkdir(parents=True,exist_ok=True)
            (path/"snapshot.json").write_text(json.dumps({k:v for k,v in row.items() if k!="targets"},indent=2))
            (path/"targets.bin").write_bytes(bytes.fromhex(row["targets"]))
            (path/"spectrum.bin").write_bytes(bytes.fromhex(row["spectrum_digest"]))
            (path/"limit.txt").write_text(str(row["shift_limit"]))
            print("LIVE TASK VERIFIED AGAINST PEER CONTEXT",row["epoch"],row["anchor"],row["shift_limit"],flush=True)
            return
        except (OSError,ValueError,EOFError,struct.error) as e:
            print("Peer unavailable:",host,str(e),flush=True)
    raise SystemExit("No usable live task; no synthetic fallback or mining claim.")
if __name__=="__main__":
    main()
