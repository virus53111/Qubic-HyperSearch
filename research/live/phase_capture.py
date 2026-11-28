"""Read-only network phase check, pinned Qiner c4fa10ed ant_colony_message.h.
No wallet, mining, submission, signing, or deposit."""
import argparse
import ipaddress
import json
import socket
import struct
import unittest
from capture import ask

def parse_phase(raw, epoch, tick, initial):
    if len(raw) != 24:
        raise ValueError("prediction phase length")
    switch, first, qualified, threshold, deadline, folded = struct.unpack("<6I", raw)
    if not epoch or tick < initial or qualified > 676 or not 0 < threshold <= 8760:
        raise ValueError("invalid phase context")
    if switch:
        if not initial <= switch <= tick or first == 0:
            raise ValueError("invalid switch context")
    elif first or folded:
        raise ValueError("inconsistent training context")
    if not 0 < deadline <= 3600:
        raise ValueError("invalid prediction deadline")
    return dict(epoch=epoch, tick=tick, initial_tick=initial, phase="prediction" if switch else "training",
                switch_tick=switch, first_hour=first, qualified=qualified,
                threshold=threshold, deadline_seconds=deadline, folded_digest=folded)

def read_peer(host):
    if not ipaddress.ip_address(host).is_global:
        raise ValueError("public peer only")
    with socket.create_connection((host,21841),timeout=4) as sock:
        t=ask(sock,27,28,cap=16)
        _,epoch,tick,_,_,initial=struct.unpack("<HHIHHI",t)
        raw=ask(sock,82,83,cap=24)
        t2=ask(sock,27,28,cap=16)
        _,epoch2,tick2,_,_,initial2=struct.unpack("<HHIHHI",t2)
        if epoch2!=epoch or initial2!=initial or tick2<tick:
            raise ValueError("epoch changed during phase capture")
        result=parse_phase(raw,epoch,tick2,initial)
        result["peer"]=host
        return result

def agreement(rows):
    if len({r["peer"] for r in rows})<2:
        return None
    # Ignore ticks and changing qualification count. No assertion of quorum consensus.
    keys=("epoch","initial_tick","phase","switch_tick","first_hour","threshold","deadline_seconds")
    for a in rows:
        group=[b for b in rows if all(a[k]==b[k] for k in keys)]
        if len({b["peer"] for b in group})>=2:
            return {k:a[k] for k in keys} | {"agreeing_peers":len({b["peer"] for b in group}),
                   "qualification_counts":[b["qualified"] for b in group],
                   "folded_digests":[b["folded_digest"] for b in group]}
    return None

class Tests(unittest.TestCase):
    def test_training(self):
        self.assertEqual(parse_phase(struct.pack("<6I",0,0,131,3504,1800,0),241,200,100)["phase"],"training")
    def test_prediction(self):
        p=parse_phase(struct.pack("<6I",150,494123,230,3504,1800,123),241,200,100)
        self.assertEqual(p["phase"],"prediction")
        self.assertEqual(agreement([dict(p,peer="a"),dict(p,peer="b")])["agreeing_peers"],2)
        self.assertIsNone(agreement([dict(p,peer="a"),dict(p,peer="a")]))
        self.assertIsNone(agreement([dict(p,peer="a"),dict(p,peer="b",epoch=242)]))
    def test_invalid(self):
        for vals in [(201,1,1,4350,1800,1),(150,0,1,4350,1800,1),(0,1,1,4350,1800,0),(0,0,677,4350,1800,0)]:
            with self.assertRaises(ValueError):
                parse_phase(struct.pack("<6I",*vals),241,200,100)
        with self.assertRaises(ValueError):
            parse_phase(b"",241,200,100)

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--self-test",action="store_true")
    p.add_argument("--peer",action="append",default=[])
    args=p.parse_args()
    if args.self_test:
        unittest.main(argv=[__file__],verbosity=2)
    else:
        rows=[]
        for host in list(dict.fromkeys(args.peer))[:5]:
            try:
                row=read_peer(host)
                rows.append(row)
                print("PHASE PEER",json.dumps(row),flush=True)
            except (OSError,ValueError,EOFError,struct.error) as e:
                print("PEER UNAVAILABLE",host,str(e),flush=True)
        result=agreement(rows)
        if result is None:
            raise SystemExit("No two-peer phase agreement; no phase assumption")
        print("PHASE AGREEMENT",json.dumps(result),flush=True)
