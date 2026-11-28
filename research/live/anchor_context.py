"""Anchor-bound public context for provider job verification (read-only).
Pinned Qiner c4fa10ed ant_colony_message.h and fetchAnchorDigest.
No wallet, submission, operator signature or assumed pool authorization.
"""
import argparse
import ipaddress
import json
import pathlib
import secrets
import socket
import struct
import time
import unittest
from capture import ask, recv_exact, k12

TICK_BYTES = 139376
MAX_BACK = 8

def digest_tick(raw, epoch, anchor):
    if len(raw) != TICK_BYTES:
        raise ValueError("TickData ABI mismatch")
    computor, actual_epoch, tick = struct.unpack_from("<HHI", raw)
    if computor >= 676 or actual_epoch != epoch or tick != anchor:
        raise ValueError("TickData identity mismatch")
    return k12(struct.pack("<I", anchor) + k12(raw))

def fetch_tick(sock, epoch, anchor):
    # Core may return a BROADCAST_FUTURE_TICK_DATA rather than a regular RPC
    # response. Match epoch/tick in the payload as well as message type.
    tag = secrets.randbelow(0xffffffff)+1
    sock.sendall((12).to_bytes(3,"little")+bytes([16])+struct.pack("<II",tag,anchor))
    deadline=time.monotonic()+5
    total=0
    while total<16*1024*1024:
        h=recv_exact(sock,8,deadline)
        size=int.from_bytes(h[:3],"little")
        if not 8<=size<=4*1024*1024:
            raise ValueError("bad response size")
        raw=recv_exact(sock,size-8,deadline)
        total+=size
        echo=int.from_bytes(h[4:],"little")
        if h[3]==35 and size==8 and echo==tag:
            return None
        if h[3]==8 and len(raw)==TICK_BYTES:
            if struct.unpack_from("<HI",raw,2)!=(epoch,anchor):
                continue
            return digest_tick(raw,epoch,anchor)
        if h[3]==8 and echo==tag:
            raise ValueError("unexpected TickData ABI")
    raise ValueError("tick byte budget")

def parse_task(raw, epoch, anchor, data_hash):
    if len(raw)<20:
        raise ValueError("short task")
    tick,echo,ep,valid,_,base,limit=struct.unpack_from("<IIHBBII",raw)
    data=raw[20:]
    if valid!=1 or echo!=anchor or ep!=epoch or tick<anchor or limit>168 or len(data)!=8760+limit:
        raise ValueError("task context mismatch")
    if any(v>1 for v in data) or k12(data[:8760])!=data_hash:
        raise ValueError("target hash mismatch")
    return base,limit,data

def read_context(host, requested=None):
    if not ipaddress.ip_address(host).is_global:
        raise ValueError("public node only")
    with socket.create_connection((host,21841),timeout=4) as sock:
        _,epoch,now,_,_,initial=struct.unpack("<HHIHHI",ask(sock,27,28,cap=16))
        context=ask(sock,76,77,cap=120)
        if len(context)!=120:
            raise ValueError("context ABI")
        threshold,freshness,count,free,children,ep,_=struct.unpack_from("<IIIIIHH",context,96)
        if ep!=epoch or not 0<threshold<=8760 or not freshness or now<=initial+1:
            raise ValueError("epoch mismatch")
        if not any(context[:32]) or not any(context[64:96]):
            raise ValueError("missing digest")
        anchor=None;digest=None
        candidates=[requested] if requested is not None else range(now-1,max(initial,now-1-MAX_BACK),-1)
        for t in candidates:
            if not initial<=t<now or now-t>=freshness:
                raise ValueError("anchor not fresh")
            d=fetch_tick(sock,epoch,t)
            if d is not None:
                anchor,digest=t,d
                break
        if anchor is None:
            raise ValueError("no anchor data")
        base,limit,targets=parse_task(ask(sock,80,81,struct.pack("<I",anchor),cap=8948),
                                      epoch,anchor,context[64:96])
        _,ep2,now2,_,_,init2=struct.unpack("<HHIHHI",ask(sock,27,28,cap=16))
        if ep2!=epoch or init2!=initial or now2<now or now2-anchor>=freshness:
            raise ValueError("context expired")
        return {"epoch":epoch,"anchor":anchor,"anchor_digest":digest.hex(),"spectrum_digest":context[:32].hex(),
                "topology_hash":context[32:64].hex(),"first_frame_k12":context[64:96].hex(),
                "targets_k12":k12(targets).hex(),"targets":targets.hex(),"base_hour":base,
                "shift_limit":limit,"threshold":threshold,"freshness_window":freshness,
                "observed_tick":now2,"remaining_ticks":freshness-(now2-anchor),"peer":host,
                "authority":"PUBLIC_PEER_UNVERIFIED","captured_unix":int(time.time())}

def verify_pool_context(ack,job,ctx):
    # Match exact live task context. A successful comparison still does not
    # establish provider share semantics, parent lineage or authorization.
    if job.get("anchorTick")!=ctx["anchor"]:
        raise ValueError("pool anchor mismatch")
    pairs=((job.get("seed"),ctx["spectrum_digest"]),
           (job.get("anchorDigest"),ctx["anchor_digest"]),
           (ack.get("dataHash"),ctx["first_frame_k12"]))
    for a,b in pairs:
        if not isinstance(a,str) or a.lower()!=b:
            raise ValueError("pool context mismatch")
    if "epoch" in job and job["epoch"]!=ctx["epoch"]:
        raise ValueError("pool epoch mismatch")
    if "shiftLimit" in job and job["shiftLimit"]!=ctx["shift_limit"]:
        raise ValueError("pool shift limit mismatch")
    return {"context_matches":True,"authority":"UNVERIFIED","submissions":0}

class Tests(unittest.TestCase):
    def test_digest(self):
        raw=struct.pack("<HHI",1,241,100)+bytes(TICK_BYTES-8)
        self.assertEqual(digest_tick(raw,241,100),k12(struct.pack("<I",100)+k12(raw)))
        for data,ep,tick in [(raw,242,100),(raw,241,101),(raw[:-1],241,100)]:
            with self.assertRaises(ValueError):
                digest_tick(data,ep,tick)
    def test_task(self):
        targets=bytes(8763)
        raw=struct.pack("<IIHBBII",101,100,241,1,0,500,3)+targets
        self.assertEqual(parse_task(raw,241,100,k12(targets[:8760])),(500,3,targets))
        with self.assertRaises(ValueError):
            parse_task(raw,241,101,k12(targets[:8760]))
        with self.assertRaises(ValueError):
            parse_task(raw,241,100,bytes(32))
    def test_context(self):
        ctx={"anchor":100,"spectrum_digest":"01"*32,"anchor_digest":"02"*32,
             "first_frame_k12":"03"*32,"epoch":241,"shift_limit":3}
        ack={"dataHash":"03"*32}
        job={"anchorTick":100,"seed":"01"*32,"anchorDigest":"02"*32,"epoch":241,"shiftLimit":3}
        self.assertTrue(verify_pool_context(ack,job,ctx)["context_matches"])
        for bad in (dict(job,anchorTick=101),dict(job,anchorDigest="00"*32),dict(job,seed="00"*32),dict(job,shiftLimit=4)):
            with self.assertRaises(ValueError):
                verify_pool_context(ack,bad,ctx)

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--self-test",action="store_true")
    p.add_argument("--peer",action="append",default=[])
    p.add_argument("--out",default="anchor-context.json")
    args=p.parse_args()
    if args.self_test:
        unittest.main(argv=[__file__],verbosity=2)
    else:
        for host in list(dict.fromkeys(args.peer))[:5]:
            try:
                ctx=read_context(host)
                pathlib.Path(args.out).write_text(json.dumps(ctx,indent=2))
                print("ANCHOR CONTEXT",json.dumps({k:v for k,v in ctx.items() if k!="targets"}),flush=True)
                break
            except (OSError,ValueError,EOFError,struct.error) as e:
                print("PEER UNAVAILABLE",host,str(e),flush=True)
        else:
            raise SystemExit("No usable anchor context; no synthetic fallback")
