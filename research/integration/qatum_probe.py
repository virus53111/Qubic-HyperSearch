"""Qatum v2 compatibility probe. Subscribes only with explicitly supplied public wallet.
No GPU, no share submission, no signing, no deposit, no auto-mining.
Old scalar score protocol is NOT proof of current BPP9000 compatibility.
"""
import argparse
import json
import re
import socket
import ssl
import time
import unittest
import pathlib
import sys
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parents[1]/'live'))

HOST = "qubic.pool-pay.com"
PORT = 3011
MAX_LINE = 128 * 1024
ID = re.compile(r"[A-Z]{60}\Z")
HEX32 = re.compile(r"[0-9a-fA-F]{64}\Z")

def check(condition, message):
    if not condition:
        raise ValueError(message)

def uint(obj, field, lo, hi):
    val = obj.get(field)
    check(type(val) is int and lo <= val <= hi, "invalid " + field)
    return val

def hex32(obj, field):
    val = obj.get(field)
    check(isinstance(val, str) and HEX32.fullmatch(val), "invalid " + field)
    return val.lower()

def unique_object(pairs):
    out = {}
    for key, value in pairs:
        check(key not in out, "duplicate JSON key")
        out[key] = value
    return out

def decode(line):
    check(len(line) <= MAX_LINE, "packet too large")
    obj = json.loads(line, object_pairs_hook=unique_object)
    check(isinstance(obj, dict), "not an object")
    uint(obj, "id", 1, 7)
    return obj

def subscribe(wallet):
    check(ID.fullmatch(wallet), "public Qubic identity must have 60 uppercase letters")
    return json.dumps({"id": 1, "wallet": wallet, "worker": "HyperSearch-probe",
                       "protocolVersion": 2}, separators=(",", ":")).encode() + b"\n"

def inspect_job(ack, job):
    check(ack.get("id") == 1 and ack.get("result") is True, "subscription refused")
    check(uint(ack, "protocolVersion", 2, 3) == 2, "unexpected negotiated version")
    digest = hex32(ack, "dataHash")
    check(job.get("id") == 7, "not a job")
    job_id = job.get("jobId")
    check(isinstance(job_id, str) and 0 < len(job_id) <= 256, "invalid job ID")
    computor = job.get("computorId")
    check(isinstance(computor, str) and ID.fullmatch(computor), "invalid computor ID")
    hex32(job, "seed")
    hex32(job, "anchorDigest")
    anchor = uint(job, "anchorTick", 1, 0xffffffff)
    threshold = uint(job, "threshold", 1, 8760)
    check(uint(job, "depth", 0, 0) == 0, "root only")
    check(uint(job, "parentTick", 0, 0) == 0 and
          uint(job, "parentSolutionIndexInTick", 0xffffffff, 0xffffffff) == 0xffffffff,
          "non-root parent")
    check("parentAnnHex" in job and job["parentAnnHex"] is None, "unexpected parent ANN")
    # Optional extension fields are reported, not trusted as proof of consensus compatibility.
    extra = sorted(k for k in ("epoch", "shiftLimit", "parentShift", "parentRating",
                               "freshnessWindow", "targets", "targetsHex", "dataHash")
                   if k in job)
    return {"job_received": True, "root_only": True, "anchor_tick": anchor,
            "threshold": threshold, "first_frame_hash_present": bool(digest),
            "additional_context_fields": extra,
            "current_scorer_compatibility": "UNVERIFIED",
            "submissions": 0, "accepted": 0}

def live(wallet, peers=()):
    request = subscribe(wallet)
    ctx = ssl.create_default_context()
    start = time.monotonic()
    with socket.create_connection((HOST, PORT), timeout=5) as raw:
        with ctx.wrap_socket(raw, server_hostname=HOST) as sock:
            sock.settimeout(5)
            sock.sendall(request)  # sole outgoing application message
            data = bytearray()
            ack = None
            pending = None
            for _ in range(64):
                deadline = start + 20
                while b"\n" not in data:
                    remaining = deadline - time.monotonic()
                    check(remaining > 0, "probe deadline")
                    sock.settimeout(min(5, remaining))
                    chunk = sock.recv(4096)
                    check(bool(chunk), "connection closed")
                    data.extend(chunk)
                    check(len(data) <= MAX_LINE + 4096, "response buffer exceeded")
                line, _, rest = data.partition(b"\n")
                data = bytearray(rest)
                obj = decode(line)
                if obj["id"] == 1:
                    check(obj.get("result") is True, "subscription refused")
                    ack = obj
                elif obj["id"] == 7:
                    pending = obj
                if ack is not None and pending is not None:
                    report = inspect_job(ack, pending)
                    if peers:
                        # Independent exact anchor-bound context, not a local task
                        # refreshed at a different hour. Close pool before node I/O.
                        pair = (ack, pending, report)
                        break
                    return report
            else:
                raise ValueError("no complete subscribe/job pair")
    if peers:
        from anchor_context import read_context, verify_pool_context
        ack, job, report = pair
        for host in list(dict.fromkeys(peers))[:2]:
            try:
                ctx = read_context(host, requested=job["anchorTick"])
            except (OSError, ValueError, EOFError) as exc:
                report["context_probe_error"] = str(exc)
                continue
            # A context mismatch must fail, not silently select another peer.
            report.update(verify_pool_context(ack, job, ctx))
            report["context_epoch"] = ctx["epoch"]
            report["context_shift_limit"] = ctx["shift_limit"]
            report["context_remaining_ticks"] = ctx["remaining_ticks"]
            return report
        report["context_matches"] = False
        return report
    raise ValueError("no complete subscribe/job pair")

class Tests(unittest.TestCase):
    def setUp(self):
        self.ack = {"id": 1, "result": True, "protocolVersion": 2, "dataHash": "01"*32}
        self.job = {"id": 7, "jobId": "fixture", "computorId": "A"*60, "seed": "02"*32,
                    "anchorDigest": "03"*32, "anchorTick": 123, "threshold": 4350,
                    "depth": 0, "parentTick": 0, "parentSolutionIndexInTick": 4294967295,
                    "parentAnnHex": None}
    def test_valid_but_unverified(self):
        self.assertEqual(inspect_job(self.ack, self.job)["current_scorer_compatibility"], "UNVERIFIED")
    def test_parent(self):
        with self.assertRaises(ValueError):
            inspect_job(self.ack, dict(self.job, parentAnnHex="00"))
    def test_legacy_or_version_mismatch(self):
        for v in (1, 3):
            with self.assertRaises(ValueError):
                inspect_job(dict(self.ack, protocolVersion=v), self.job)
    def test_bad_hex(self):
        with self.assertRaises(ValueError):
            inspect_job(self.ack, dict(self.job, seed="zz"*32))
    def test_missing_anchor(self):
        j = dict(self.job)
        del j["anchorTick"]
        with self.assertRaises(ValueError):
            inspect_job(self.ack, j)
    def test_threshold_bool(self):
        with self.assertRaises(ValueError):
            inspect_job(self.ack, dict(self.job, threshold=True))
    def test_duplicate(self):
        with self.assertRaises(ValueError):
            decode(b'{"id":7,"id":1}')
    def test_subscription_only(self):
        self.assertEqual(json.loads(subscribe("A"*60))["id"], 1)
        with self.assertRaises(ValueError):
            subscribe("invalid")

if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    group = p.add_mutually_exclusive_group(required=True)
    group.add_argument("--self-test", action="store_true")
    group.add_argument("--wallet", help="your own public identity only, never a seed")
    p.add_argument("--peer", action="append", default=[], help="independent public node for exact anchor check; max two")
    args = p.parse_args()
    if args.self_test:
        unittest.main(argv=[__file__], verbosity=2)
    else:
        try:
            print(json.dumps(live(args.wallet, args.peer), indent=2))
        except (ValueError, OSError) as exc:
            raise SystemExit("Probe failed closed: " + str(exc))
