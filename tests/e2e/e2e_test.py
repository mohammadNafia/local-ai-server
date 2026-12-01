#!/usr/bin/env python3
"""
Real end-to-end test of the Local AI Server on this Windows machine — no mocks.

It launches the published server (artifacts/server) on the LAN, then, through real HTTP over the LAN address:
  1. installs / verifies the llama.cpp engine and the Fast model (downloads only if missing),
  2. starts the AI and checks the engine is OUR child process bound to 127.0.0.1 (not Ollama, not exposed),
  3. pairs client A with the QR link (client side) + host approval (host side),
  4. asks a question and verifies a real token stream + the host's real date,
  5. uses the OpenAI-compatible endpoint (stream and non-stream),
  6. pairs client B and runs A and B concurrently (queue + per-device isolation),
  7. optionally runs a client inside WSL (a separate VM / network stack) when available,
  8. kills the engine process and verifies automatic recovery,
  9. restarts the whole server and verifies the device reconnects with its saved token,
 10. revokes client A and verifies it is rejected while B keeps working,
 11. checks unauthenticated access is refused and the raw engine port is unreachable from the LAN,
 12. browses mDNS for _localai._tcp.local,
 13. audits the server's and engine's TCP connections during inference (no internet peers = offline-capable),
and writes DOCS/evidence/E2E_RESULTS.md + e2e_results.json.

Usage:  python tests/e2e/e2e_test.py [--port 47800] [--keep-running] [--skip-wsl]
"""
from __future__ import annotations

import argparse
import datetime as dt
import ipaddress
import json
import os
import socket
import subprocess
import sys
import time
import urllib.parse

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, os.path.join(ROOT, "scripts"))
import localai_client as client  # noqa: E402

RESULTS: list[dict] = []
FACTS: dict = {}


def step(name):
    def wrap(fn):
        def run(*a, **k):
            t0 = time.time()
            print(f"\n=== {name}")
            try:
                detail = fn(*a, **k) or ""
                RESULTS.append({"step": name, "ok": True, "seconds": round(time.time() - t0, 2), "detail": detail})
                print(f"    PASS ({time.time() - t0:.1f}s) {detail}")
            except Exception as e:  # noqa: BLE001 - record and continue to the next step
                RESULTS.append({"step": name, "ok": False, "seconds": round(time.time() - t0, 2), "detail": f"{type(e).__name__}: {e}"})
                print(f"    FAIL {type(e).__name__}: {e}")
        return run
    return wrap


class Host:
    """The host side: launches the server process and talks to the admin API on loopback (as the dashboard does)."""

    def __init__(self, port: int, offline_sim: bool = False):
        self.port = port
        self.offline_sim = offline_sim
        self.proc = None
        self.data = os.environ.get("LAI_DATA_DIR") or os.path.join(os.environ["LOCALAPPDATA"], "LocalAIServer")
        self.local = f"http://127.0.0.1:{port}"

    def start(self):
        dll = os.path.join(ROOT, "artifacts", "server", "LocalAiServer.Api.dll")
        if not os.path.exists(dll):
            sys.exit("Publish first: dotnet publish BACKEND/src/Api -c Release -o artifacts/server")
        env = dict(os.environ, LAI_PORT=str(self.port))
        env.pop("LAI_LOOPBACK_ONLY", None)
        if self.offline_sim:
            # "internet unplugged" for the server process: every outbound HTTP(S) request goes to a dead proxy (port 9 = discard).
            # Loopback (the engine) and inbound LAN traffic are unaffected, exactly like a router without an internet uplink.
            env.update(HTTP_PROXY="http://127.0.0.1:9", HTTPS_PROXY="http://127.0.0.1:9", ALL_PROXY="http://127.0.0.1:9", NO_PROXY="")
        log = open(os.path.join(ROOT, "artifacts", "e2e-server.log"), "a", encoding="utf-8")
        self.proc = subprocess.Popen(["dotnet", dll], cwd=os.path.dirname(dll), env=env, stdout=log, stderr=subprocess.STDOUT,
                                     creationflags=getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0))
        for _ in range(60):
            try:
                client._request("GET", self.local + "/api/health", timeout=2)
                break
            except Exception:  # noqa: BLE001 - not up yet
                time.sleep(0.5)
        else:
            raise RuntimeError("server did not start")
        with open(os.path.join(self.data, "admin.key"), encoding="utf-8") as f:
            self.key = f.read().strip()

    def stop(self):
        if self.proc and self.proc.poll() is None:
            subprocess.run(["taskkill", "/PID", str(self.proc.pid), "/T", "/F"], capture_output=True)
            self.proc.wait(20)
        self.proc = None

    def admin(self, method, path, body=None, timeout=120):
        import urllib.request
        data = json.dumps(body).encode() if body is not None else None
        req = urllib.request.Request(self.local + path, data=data, method=method)
        req.add_header("Content-Type", "application/json")
        req.add_header("X-Admin-Key", self.key)
        with urllib.request.urlopen(req, timeout=timeout) as r:
            text = r.read().decode()
            return json.loads(text) if text else None

    def lan_url(self):
        return self.admin("GET", "/api/admin/overview")["urls"][0]

    def wait_ready(self, timeout=240):
        t0 = time.time()
        while time.time() - t0 < timeout:
            st = self.admin("GET", "/api/admin/runtime")["status"]
            if st["state"] == "ready":
                return st
            # ENGINE_CRASHED is transient: the supervisor restarts the engine after a short delay
            if st["state"] == "error" and st["lastError"] != "ENGINE_CRASHED":
                raise RuntimeError("runtime error: " + str(st["lastError"]))
            time.sleep(0.5)
        raise TimeoutError("runtime not ready")


def pair(host: Host, name: str, base: str):
    """Client side uses only what the QR contains; the host approves through its own API, like pressing Approve."""
    session = host.admin("POST", "/api/admin/pairing?forceNew=true")
    qr = session["url"]
    parsed = urllib.parse.urlparse(qr)
    code = urllib.parse.parse_qs(parsed.fragment)["code"][0]
    target = base or f"{parsed.scheme}://{parsed.netloc}"
    _, claim = client._request("POST", target + "/api/pair", {"code": code, "deviceName": name, "platform": "script"})
    host.admin("POST", f"/api/admin/pairing-requests/{claim['requestId']}/approve")
    status, result = client._request("POST", target + "/api/pair/confirm", {"requestId": claim["requestId"], "pollSecret": claim["pollSecret"]})
    assert status == 200 and result["status"] == "paired", result
    return {"base": target, "token": result["token"], "deviceId": result["deviceId"], "qr": qr}


def ps(command):
    return subprocess.run(["powershell", "-NoProfile", "-Command", command], capture_output=True, text=True).stdout.strip()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=47800)
    ap.add_argument("--keep-running", action="store_true")
    ap.add_argument("--skip-wsl", action="store_true")
    ap.add_argument("--offline-sim", action="store_true", help="cut the server's internet access (dead proxy) and prove everything still works")
    args = ap.parse_args()
    host = Host(args.port, args.offline_sim)
    FACTS["mode"] = "offline-simulation (server has no internet)" if args.offline_sim else "online"
    A, B = {}, {}

    @step("1. Start the server on the LAN (no Ollama involved)")
    def s1():
        host.start()
        ov = host.admin("GET", "/api/admin/overview")
        FACTS["urls"] = ov["urls"]
        FACTS["hardware"] = {k: ov["hardware"][k] for k in ("cpuName", "logicalCores", "totalRamBytes", "avx2")}
        FACTS["gpus"] = [g["name"] for g in ov["hardware"]["gpus"]]
        return f"LAN urls {ov['urls']}"

    @step("1b. Internet really unavailable to the server (offline simulation only)")
    def s1b():
        if not args.offline_sim:
            return "skipped (online run)"
        target = next(m for m in host.admin("GET", "/api/admin/models")["models"] if m["state"] in ("notInstalled", "partial"))
        mid = target["model"]["id"]
        host.admin("POST", f"/api/admin/models/{mid}/install", {"confirm": True})
        for _ in range(60):
            job = next(m for m in host.admin("GET", "/api/admin/models")["models"] if m["model"]["id"] == mid)["job"]
            if job and job["status"] in ("failed", "completed"):
                break
            time.sleep(1)
        assert job["status"] == "failed" and job["errorCode"] == "DOWNLOAD_FAILED", job
        return f"download of '{mid}' failed with {job['errorCode']} as expected: '{job['errorMessage']}'"

    @step("2. Engine + Fast model installed and verified (downloaded by the app if missing)")
    def s2():
        models = host.admin("GET", "/api/admin/models")
        fast = next(m for m in models["models"] if m["model"]["id"] == "fast")
        if fast["state"] != "installed":
            host.admin("POST", "/api/admin/models/fast/install", {"confirm": True})
            while True:
                fast = next(m for m in host.admin("GET", "/api/admin/models")["models"] if m["model"]["id"] == "fast")
                job = fast["job"] or {}
                if fast["state"] == "installed":
                    break
                if job.get("status") in ("failed", "cancelled"):
                    raise RuntimeError(job)
                time.sleep(2)
        verified = host.admin("POST", "/api/admin/models/fast/verify", timeout=600)["ok"]
        assert verified, "sha256 verification failed"
        FACTS["model"] = {k: fast["model"][k] for k in ("id", "fileName", "sizeBytes", "sha256", "parameters", "quantization")}
        return f"{fast['model']['fileName']} sha256 re-verified on disk"

    @step("3. Start the AI: our own llama-server child, loopback only")
    def s3():
        host.admin("POST", "/api/admin/models/fast/select", {"start": True}, timeout=300)
        st = host.wait_ready()
        info = json.loads(ps(f"Get-CimInstance Win32_Process -Filter 'ProcessId={st['processId']}' | "
                             "Select-Object Name,ParentProcessId,ExecutablePath,CommandLine | ConvertTo-Json"))
        assert info["Name"] == "llama-server.exe", info["Name"]
        assert info["ParentProcessId"] == host.proc.pid, (info["ParentProcessId"], host.proc.pid)
        assert info["ExecutablePath"].lower().startswith(host.data.lower()), info["ExecutablePath"]
        assert "--host 127.0.0.1" in info["CommandLine"] and "--api-key" in info["CommandLine"]
        listen = ps(f"Get-NetTCPConnection -OwningProcess {st['processId']} -State Listen | Select-Object -ExpandProperty LocalAddress")
        assert set(listen.split()) == {"127.0.0.1"}, listen
        FACTS["runtime"] = {"engine": f"llama.cpp {st['engineVersion']}", "accelerator": st["accelerator"], "device": st["acceleratorDevice"],
                            "loadMs": st["lastLoadMs"], "engineExe": info["ExecutablePath"], "listens": listen}
        ollama = ps("Get-Process ollama -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id")
        FACTS["ollamaRunningOnMachine"] = bool(ollama)
        return f"pid {st['processId']} child of server pid {host.proc.pid}, listens on {listen} only, {st['accelerator']} {st['acceleratorDevice']}, load {st['lastLoadMs']} ms"

    @step("4. Pair client A from the QR link over the LAN address")
    def s4():
        A.update(pair(host, "E2E client A", None))
        assert not urllib.parse.urlparse(A["base"]).hostname.startswith("127."), A["base"]
        return f"QR -> {A['base']}/pair#code=... ; device {A['deviceId']}"

    @step("5. Ask a question over the LAN: real token stream + host's real date")
    def s5():
        info = client.stream_answer(A["base"], A["token"], "What is today's date? Reply with the date only.", quiet=True)
        assert "error" not in info, info.get("error")
        today = dt.date.today()
        text = info["text"]
        FACTS["dateAnswer"] = text.strip()
        assert str(today.year) in text and (today.strftime("%B") in text or today.isoformat() in text or f"{today.month:02d}" in text), text
        info2 = client.stream_answer(A["base"], A["token"], "Explain in three sentences what a local AI server is.", quiet=True)
        u = info2["usage"]
        assert u["completionTokens"] > 10
        FACTS["chatMetrics"] = u
        FACTS["answer"] = info2["text"].strip()
        return f"date answer '{text.strip()}' ; {u['completionTokens']} tokens, first token {u['firstTokenMs']} ms, {u['tokensPerSecond']} tok/s"

    @step("6. Streaming really streams (many token events, first before last)")
    def s6():
        res = client._request("POST", A["base"] + "/api/chat/stream", {"message": "Count from 1 to 30 separated by commas."}, token=A["token"], stream=True)
        times, t0 = [], time.time()
        for event, _ in client.sse_events(res):
            if event == "token":
                times.append(time.time() - t0)
        assert len(times) > 10, len(times)
        spread = times[-1] - times[0]
        FACTS["streaming"] = {"tokenEvents": len(times), "firstEventS": round(times[0], 3), "lastEventS": round(times[-1], 3)}
        return f"{len(times)} token events spread over {spread:.2f}s"

    @step("7. OpenAI-compatible endpoint (non-stream + stream)")
    def s7():
        _, r = client._request("POST", A["base"] + "/v1/chat/completions",
                               {"model": "fast", "messages": [{"role": "user", "content": "Say OK."}], "max_tokens": 10}, token=A["token"])
        assert r["object"] == "chat.completion" and r["choices"][0]["message"]["content"], r
        res = client._request("POST", A["base"] + "/v1/chat/completions",
                              {"messages": [{"role": "user", "content": "Say hello."}], "stream": True}, token=A["token"], stream=True)
        chunks = [d for _, d in client.sse_events(res)]
        assert chunks[-1] == "[DONE]" and len(chunks) > 2
        _, models = client._request("GET", A["base"] + "/v1/models", token=A["token"])
        return f"non-stream '{r['choices'][0]['message']['content'].strip()}', {len(chunks)} stream chunks, models {[m['id'] for m in models['data']]}"

    @step("8. Two devices at once: queue + isolation")
    def s8():
        import threading
        B.update(pair(host, "E2E client B", None))
        out = {}

        def ask(name, c):
            res = client._request("POST", c["base"] + "/api/chat/stream", {"message": "Write a haiku about Wi-Fi."}, token=c["token"], stream=True)
            ev = [e for e, _ in client.sse_events(res)]
            out[name] = ev
        threads = [threading.Thread(target=ask, args=(n, c)) for n, c in (("A", A), ("B", B))]
        for t in threads:
            t.start()
            time.sleep(0.05)
        for t in threads:
            t.join(300)
        assert out["A"][-1] == "done" and out["B"][-1] == "done", out
        queued = [n for n, ev in out.items() if "queued" in ev]
        _, convA = client._request("GET", A["base"] + "/api/conversations", token=A["token"])
        _, convB = client._request("GET", B["base"] + "/api/conversations", token=B["token"])
        assert not ({c["id"] for c in convA} & {c["id"] for c in convB})
        try:
            client._request("GET", B["base"] + f"/api/conversations/{convA[0]['id']}", token=B["token"])
            raise AssertionError("B could read A's conversation")
        except client.ClientError as e:
            assert e.status == 404
        return f"both answered; queued: {queued or 'none (both fitted)'}; B cannot read A's conversations (404)"

    @step("9. A client in WSL (separate VM, own network stack)")
    def s9():
        if args.skip_wsl:
            return "skipped"
        probe = subprocess.run(["wsl", "-e", "python3", "-c", "print(1)"], capture_output=True, text=True, timeout=180)
        if probe.returncode != 0:
            return "WSL not available - skipped"
        wsl_ip = subprocess.run(["wsl", "-e", "hostname", "-I"], capture_output=True, text=True).stdout.split()[0]
        lan = urllib.parse.urlparse(host.lan_url()).hostname
        script = "/mnt/" + ROOT[0].lower() + ROOT[2:].replace("\\", "/") + "/scripts/localai_client.py"
        session = host.admin("POST", "/api/admin/pairing?forceNew=true")
        env = "LOCALAI_CLIENT_CONFIG=/tmp/lai_e2e.json"
        pairing = subprocess.Popen(["wsl", "-e", "sh", "-c", f"{env} python3 '{script}' pair '{session['url']}' --name 'WSL client'"],
                                   stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        rid = None
        for _ in range(60):
            pending = host.admin("GET", "/api/admin/pairing-requests")
            if pending:
                rid = pending[0]["requestId"]
                address = pending[0]["address"]
                break
            time.sleep(0.5)
        assert rid, "WSL pairing request never arrived (firewall?) " + (pairing.communicate(timeout=5)[0] if pairing.poll() is not None else "")
        host.admin("POST", f"/api/admin/pairing-requests/{rid}/approve")
        pairing.wait(60)
        ask = subprocess.run(["wsl", "-e", "sh", "-c", f"{env} python3 '{script}' ask 'Name one planet. One word.'"], capture_output=True, text=True, timeout=300)
        assert ask.returncode == 0 and ask.stdout.strip(), ask.stdout + ask.stderr
        FACTS["wsl"] = {"wslIp": wsl_ip, "serverSawAddress": address, "answer": ask.stdout.strip()}
        return f"WSL {wsl_ip} -> {lan}: paired (server saw {address}) and answered '{ask.stdout.strip()}'"

    @step("10. Engine crash -> automatic restart")
    def s10():
        st = host.admin("GET", "/api/admin/runtime")["status"]
        subprocess.run(["taskkill", "/PID", str(st["processId"]), "/F"], capture_output=True)
        time.sleep(1)
        t0 = time.time()
        st2 = host.wait_ready(240)
        assert st2["processId"] != st["processId"] and st2["restarts"] >= 1, st2
        info = client.stream_answer(A["base"], A["token"], "Reply with the word ready.", quiet=True)
        assert "error" not in info, info
        audit = json.dumps(host.admin("GET", "/api/admin/audit?limit=30"))
        assert "runtime.crashed" in audit and "runtime.restarted" in audit
        return f"killed pid {st['processId']}; back as pid {st2['processId']} in {time.time() - t0:.1f}s, restarts={st2['restarts']}"

    @step("11. Restart the whole server; device reconnects with its saved token")
    def s11():
        host.stop()
        host.start()
        _, me = client._request("GET", A["base"] + "/api/me", token=A["token"])
        info = client.stream_answer(A["base"], A["token"], "Reply with the word back.", quiet=True)
        assert "error" not in info, info
        return f"after restart /api/me = {me['displayName']}; chat ok (model auto-started)"

    @step("12. Revoke client A: A rejected, B unaffected")
    def s12():
        host.admin("DELETE", f"/api/admin/devices/{A['deviceId']}")
        try:
            client._request("GET", A["base"] + "/api/me", token=A["token"])
            raise AssertionError("revoked device accepted")
        except client.ClientError as e:
            assert e.status == 401 and e.code == "DEVICE_REVOKED", (e.status, e.code)
        _, me = client._request("GET", B["base"] + "/api/me", token=B["token"])
        return f"A -> 401 DEVICE_REVOKED; B still works ({me['displayName']})"

    @step("13. Unauthenticated access and the raw engine port")
    def s13():
        for path, body in (("/api/chat", {"message": "hi"}), ("/v1/chat/completions", {"messages": [{"role": "user", "content": "hi"}]})):
            try:
                client._request("POST", B["base"] + path, body)
                raise AssertionError(path + " accepted without token")
            except client.ClientError as e:
                assert e.status == 401, (path, e.status)
        try:
            client._request("GET", B["base"] + "/api/admin/overview")
            raise AssertionError("admin reachable from LAN")
        except client.ClientError as e:
            assert e.status == 403
        st = host.admin("GET", "/api/admin/runtime")["status"]
        lan_ip = urllib.parse.urlparse(B["base"]).hostname
        s = socket.socket()
        s.settimeout(2)
        lan_refused = s.connect_ex((lan_ip, st["loopbackPort"])) != 0
        s.close()
        assert lan_refused, "engine port reachable on the LAN address"
        try:
            client._request("GET", f"http://127.0.0.1:{st['loopbackPort']}/v1/models")
            raise AssertionError("engine answered without its per-run key")
        except client.ClientError as e:
            assert e.status == 401
        return f"no-token -> 401; admin from LAN -> 403; engine port {st['loopbackPort']} closed on {lan_ip}, 401 without key on loopback"

    @step("14. mDNS discovery of _localai._tcp.local")
    def s14():
        found = client.discover(3.0)
        assert found, "no mDNS answer"
        FACTS["mdns"] = found
        return "; ".join(f"{f['instance']} @ {f['addresses']}:{f['port']}" for f in found)

    @step("15. Connection audit during inference (offline capability)")
    def s15():
        import threading
        st = host.admin("GET", "/api/admin/runtime")["status"]
        pids = [host.proc.pid, st["processId"]]
        seen = set()
        stop = threading.Event()

        def sample():
            while not stop.is_set():
                for pid in pids:
                    for line in ps(f"Get-NetTCPConnection -OwningProcess {pid} -ErrorAction SilentlyContinue | "
                                   "Where-Object { $_.State -ne 'Listen' } | ForEach-Object { $_.RemoteAddress }").split():
                        seen.add(line)
                time.sleep(0.3)
        t = threading.Thread(target=sample)
        t.start()
        client.stream_answer(B["base"], B["token"], "Give me three tips for studying.", quiet=True)
        stop.set()
        t.join()
        public = [a for a in seen if a not in ("0.0.0.0", "::") and not ipaddress.ip_address(a).is_private and not ipaddress.ip_address(a).is_loopback]
        FACTS["remotePeersDuringInference"] = sorted(seen)
        assert not public, f"internet peers during inference: {public}"
        return f"peers seen: {sorted(seen)} (all loopback/private: no internet needed)"

    @step("16. Metrics recorded")
    def s16():
        u = host.admin("GET", "/api/admin/usage?hours=2")["summary"]
        FACTS["usage"] = {k: u[k] for k in ("requests", "errors", "cancelled", "completionTokens", "avgFirstTokenMs", "avgTotalMs", "avgTokensPerSecond", "p95TotalMs")}
        assert u["requests"] >= 8
        return json.dumps(FACTS["usage"])

    for s in ((s1, s1b) if args.offline_sim else (s1,)) + (s2, s3, s4, s5, s6, s7, s8, s9, s10, s11, s12, s13, s14, s15, s16):
        s()
    if not args.keep_running:
        host.stop()
    write_report("_OFFLINE_SIM" if args.offline_sim else "")
    return 0 if all(r["ok"] for r in RESULTS) else 1


def write_report(suffix=""):
    out = os.path.join(ROOT, "DOCS", "evidence")
    os.makedirs(out, exist_ok=True)
    stamp = dt.datetime.now().astimezone().isoformat(timespec="seconds")
    with open(os.path.join(out, f"e2e_results{suffix.lower()}.json"), "w", encoding="utf-8") as f:
        json.dump({"ranAt": stamp, "results": RESULTS, "facts": FACTS}, f, indent=2)
    lines = [f"# End-to-end test results{' (offline simulation)' if suffix else ''}", "", f"Run: {stamp} on this Windows host, real server + real model (no mocks). Mode: {FACTS.get('mode')}.", "",
             "| Step | Result | Time | Detail |", "|---|---|---|---|"]
    for r in RESULTS:
        lines.append(f"| {r['step']} | {'PASS' if r['ok'] else 'FAIL'} | {r['seconds']} s | {str(r['detail']).replace('|', '/')} |")
    lines += ["", "## Facts", "", "```json", json.dumps(FACTS, indent=2), "```", ""]
    with open(os.path.join(out, f"E2E_RESULTS{suffix}.md"), "w", encoding="utf-8") as f:
        f.write("\n".join(lines))
    passed = sum(r["ok"] for r in RESULTS)
    print(f"\n{passed}/{len(RESULTS)} steps passed. Report: DOCS/evidence/E2E_RESULTS{suffix}.md")


if __name__ == "__main__":
    sys.exit(main())
