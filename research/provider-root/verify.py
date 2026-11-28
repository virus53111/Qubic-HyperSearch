"""Verify the sanitized PoolPay root job observed on the user's PC.
No wallet, computor identity, job ID, subscription, search or submit.
The exact anchor must be obtained from a public node, never substituted.
"""
import json
import pathlib
import sys
import unittest
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parents[1]/"live"))
from anchor_context import read_context, verify_pool_context

def root_report(report, ctx):
    ack, job = report["ack"], report["job"]
    if report["response_protocol"] != 3:
        raise ValueError("unexpected observed server protocol")
    if (job["depth"],job["parentTick"],job["parentSolutionIndexInTick"],
        job["parentScore"],job["parentAnnHex"]) != (1,0,4294967295,4294967295,None):
        raise ValueError("not the observed root sentinel")
    verify_pool_context(ack,job,ctx)
    if ack["topologyHash"].lower()!=ctx["topology_hash"]:
        raise ValueError("topology mismatch")
    if type(job["threshold"]) is not int or not 0<job["threshold"]<=8760:
        raise ValueError("invalid pool threshold")
    return {"context_matches":True,"epoch":ctx["epoch"],"anchor":ctx["anchor"],
            "shift_limit":ctx["shift_limit"],"pool_threshold":job["threshold"],
            "network_threshold":ctx["threshold"],"remaining_ticks_at_check":ctx["remaining_ticks"],
            "root":True,"peer":ctx["peer"],"authority":"PUBLIC_PEER_UNVERIFIED",
            "identity_redacted":True,"search_performed":False,"submitted":0,"accepted":0,"paid":0}

class Tests(unittest.TestCase):
    def test_sentinel_and_topology(self):
        f=json.loads(pathlib.Path(__file__).with_name("observed-root.json").read_text())
        c=dict(anchor=f["job"]["anchorTick"],anchor_digest=f["job"]["anchorDigest"],
               spectrum_digest=f["job"]["seed"],first_frame_k12=f["ack"]["dataHash"],
               topology_hash=f["ack"]["topologyHash"],epoch=241,shift_limit=79,threshold=4350,
               remaining_ticks=500,peer="fixture")
        self.assertTrue(root_report(f,c)["context_matches"])
        with self.assertRaises(ValueError):
            root_report(f,dict(c,anchor_digest="00"*32))
        with self.assertRaises(ValueError):
            root_report(f,dict(c,topology_hash="00"*32))
        f["job"]["depth"]=0
        with self.assertRaises(ValueError):
            root_report(f,c)

if __name__=="__main__":
    if "--self-test" in sys.argv:
        unittest.main(argv=[__file__],verbosity=2)
    else:
        f=json.loads(pathlib.Path(__file__).with_name("observed-root.json").read_text())
        for host in ("82.197.173.130","5.39.222.64","82.197.173.129"):
            try:
                c=read_context(host,requested=f["job"]["anchorTick"])
            except (OSError,ValueError,EOFError) as e:
                print("PEER UNAVAILABLE",host,str(e),flush=True)
                continue
            result=root_report(f,c)
            pathlib.Path("observed-root-context.json").write_text(json.dumps(c,indent=2))
            print("POOL CONTEXT MATCH",json.dumps(result),flush=True)
            break
        else:
            raise SystemExit("No usable exact anchor; no match claimed")
