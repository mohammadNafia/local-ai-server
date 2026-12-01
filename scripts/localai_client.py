#!/usr/bin/env python3
"""
Local AI Server — command-line client (Python 3.9+, standard library only).

Any computer on the same network can use the host's AI with this one file:

    python localai_client.py discover                      # find servers via mDNS (_localai._tcp.local)
    python localai_client.py pair 123456 --name "Lab PC"   # pair with the 6-digit code (or paste the QR link)
    python localai_client.py ask "What is a GGUF file?"     # streamed answer
    python localai_client.py chat                          # interactive chat (Ctrl+C to quit)
    python localai_client.py openai "Hello"                # same, through the OpenAI-compatible /v1 endpoint

The device token is saved in ~/.localai_client.json (one entry per server). It is never printed.
"""
from __future__ import annotations

import argparse
import json
import os
import random
import socket
import struct
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

CONFIG = os.environ.get("LOCALAI_CLIENT_CONFIG", os.path.join(os.path.expanduser("~"), ".localai_client.json"))
SERVICE = "_localai._tcp.local"


# ---------------------------------------------------------------- mDNS discovery (legacy unicast query, RFC 6762 §6.7)
def _encode_name(name: str) -> bytes:
    out = b""
    for label in name.strip(".").split("."):
        raw = label.encode()
        out += bytes([len(raw)]) + raw
    return out + b"\x00"


def _read_name(data: bytes, pos: int):
    labels, jumped, end = [], False, pos
    for _ in range(128):
        length = data[pos]
        if length == 0:
            return ".".join(labels), (end if jumped else pos + 1)
        if length & 0xC0 == 0xC0:
            if not jumped:
                end = pos + 2
            jumped = True
            pos = ((length & 0x3F) << 8) | data[pos + 1]
            continue
        labels.append(data[pos + 1: pos + 1 + length].decode(errors="replace"))
        pos += 1 + length
    raise ValueError("bad name")


def _parse(data: bytes):
    _, flags, qd, an, ns, ar = struct.unpack(">HHHHHH", data[:12])
    pos, records = 12, []
    for _ in range(qd):
        _, pos = _read_name(data, pos)
        pos += 4
    for _ in range(an + ns + ar):
        name, pos = _read_name(data, pos)
        rtype, _, _, rdlen = struct.unpack(">HHIH", data[pos: pos + 10])
        pos += 10
        rdata = data[pos: pos + rdlen]
        if rtype == 12:
            value = _read_name(data, pos)[0]
        elif rtype == 33:
            port = struct.unpack(">H", rdata[4:6])[0]
            value = (port, _read_name(data, pos + 6)[0])
        elif rtype == 16:
            items, i = [], 0
            while i < len(rdata):
                n = rdata[i]
                items.append(rdata[i + 1: i + 1 + n].decode(errors="replace"))
                i += 1 + n
            value = items
        elif rtype == 1 and rdlen == 4:
            value = socket.inet_ntoa(rdata)
        else:
            value = None
        records.append((name, rtype, value))
        pos += rdlen
    return records


def discover(wait: float = 2.0):
    query = struct.pack(">HHHHHH", random.randint(1, 65535), 0, 1, 0, 0, 0) + _encode_name(SERVICE) + struct.pack(">HH", 12, 1)
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.settimeout(0.3)
    sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_TTL, 255)
    sock.sendto(query, ("224.0.0.251", 5353))
    found, deadline = {}, time.time() + wait
    while time.time() < deadline:
        try:
            data, _ = sock.recvfrom(9000)
        except socket.timeout:
            continue
        try:
            records = _parse(data)
        except (ValueError, struct.error, IndexError):
            continue
        for name, rtype, value in records:
            if rtype == 12 and name.lower() == SERVICE:
                srv = next((v for n, t, v in records if t == 33 and n == value), None)
                if not srv:
                    continue
                addresses = sorted({v for n, t, v in records if t == 1 and n.lower() == srv[1].lower()})
                txt = next((v for n, t, v in records if t == 16 and n == value), [])
                found[value] = {"instance": value, "host": srv[1], "port": srv[0], "addresses": addresses,
                                "txt": dict(x.split("=", 1) if "=" in x else (x, "") for x in txt)}
    sock.close()
    return list(found.values())


# ---------------------------------------------------------------- HTTP helpers
def _request(method, url, body=None, token=None, stream=False, timeout=600):
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(url, data=data, method=method)
    req.add_header("Content-Type", "application/json")
    if token:
        req.add_header("Authorization", "Bearer " + token)
    try:
        res = urllib.request.urlopen(req, timeout=timeout)
    except urllib.error.HTTPError as e:
        try:
            err = json.loads(e.read().decode())
            message = err.get("error", {}).get("message") or str(err)
            code = err.get("error", {}).get("code")
        except Exception:  # noqa: BLE001 - any unreadable error body
            message, code = e.reason, None
        raise ClientError(e.code, code, message) from None
    if stream:
        return res
    text = res.read().decode()
    return res.status, (json.loads(text) if text else None)


class ClientError(Exception):
    def __init__(self, status, code, message):
        super().__init__(f"HTTP {status} {code or ''}: {message}")
        self.status, self.code, self.message = status, code, message


def sse_events(response):
    """Yields (event, data) from a text/event-stream response."""
    event, data = None, []
    for raw in response:
        line = raw.decode("utf-8").rstrip("\r\n")
        if line == "":
            if data:
                yield event or "message", "\n".join(data)
            event, data = None, []
        elif line.startswith("event:"):
            event = line[6:].strip()
        elif line.startswith("data:"):
            data.append(line[5:].lstrip())


# ---------------------------------------------------------------- config
def load_config():
    try:
        with open(CONFIG, encoding="utf-8") as f:
            return json.load(f)
    except (OSError, ValueError):
        return {"servers": {}, "current": None}


def save_config(cfg):
    with open(CONFIG, "w", encoding="utf-8") as f:
        json.dump(cfg, f, indent=2)
    try:
        os.chmod(CONFIG, 0o600)
    except OSError:
        pass


def current(cfg, server=None):
    url = (server or cfg.get("current") or "").rstrip("/")
    entry = cfg["servers"].get(url)
    if not entry:
        sys.exit("Not paired. Run: localai_client.py pair <code> [--server URL]")
    return url, entry["token"]


# ---------------------------------------------------------------- commands
def cmd_discover(args):
    servers = discover(args.wait)
    if not servers:
        print("No Local AI Server found on this network (mDNS). Use the QR code / --server URL instead.")
        return 1
    for s in servers:
        print(f"{s['instance']}\n  host: {s['host']}  port: {s['port']}  addresses: {', '.join(s['addresses'])}  {s['txt']}")
    return 0


def resolve_server(code, server):
    if code.startswith("http"):  # the QR link: http://<ip>:47800/pair#code=p1....
        parsed = urllib.parse.urlparse(code)
        link = urllib.parse.parse_qs(parsed.fragment).get("code", [""])[0]
        return f"{parsed.scheme}://{parsed.netloc}", link
    if server:
        return server.rstrip("/"), code
    found = discover(2.0)
    if not found or not found[0]["addresses"]:
        sys.exit("No server found automatically; pass --server http://<host-ip>:47800")
    s = found[0]
    return f"http://{s['addresses'][0]}:{s['port']}", code


def cmd_pair(args):
    base, code = resolve_server(args.code, args.server)
    print(f"Pairing with {base} as \"{args.name}\"...")
    _, claim = _request("POST", base + "/api/pair", {"code": code, "deviceName": args.name, "platform": "script"})
    print("Waiting for the host to approve this device...")
    while True:
        status, result = _request("POST", base + "/api/pair/confirm", {"requestId": claim["requestId"], "pollSecret": claim["pollSecret"]})
        if status == 200 and result.get("status") == "paired":
            cfg = load_config()
            cfg["servers"][base] = {"token": result["token"], "deviceId": result["deviceId"], "serverName": result["serverName"]}
            cfg["current"] = base
            save_config(cfg)
            print(f"Paired with \"{result['serverName']}\" as {result['deviceId']}.")
            return 0
        time.sleep(2)


def stream_answer(base, token, message, conversation=None, quiet=False):
    res = _request("POST", base + "/api/chat/stream", {"message": message, "conversationId": conversation}, token=token, stream=True)
    info = {"text": ""}
    for event, data in sse_events(res):
        payload = json.loads(data)
        if event == "accepted":
            info.update(payload)
        elif event == "queued" and not quiet:
            print(f"[waiting in line: #{payload['position']}]", file=sys.stderr)
        elif event == "started" and payload.get("loadingModel") and not quiet:
            print("[loading the model...]", file=sys.stderr)
        elif event == "token":
            info["text"] += payload["text"]
            if not quiet:
                print(payload["text"], end="", flush=True)
        elif event == "done":
            info["usage"] = payload["usage"]
            info["finishReason"] = payload["finishReason"]
        elif event == "error":
            info["error"] = payload
    if not quiet:
        print()
    return info


def cmd_ask(args):
    base, token = current(load_config(), args.server)
    info = stream_answer(base, token, args.message, args.conversation)
    if "error" in info:
        print("Error:", info["error"]["message"], file=sys.stderr)
        return 2
    u = info.get("usage") or {}
    print(f"[first token {u.get('firstTokenMs')} ms | total {u.get('totalMs')} ms | {u.get('completionTokens')} tokens | {u.get('tokensPerSecond')} tok/s]",
          file=sys.stderr)
    return 0


def cmd_chat(args):
    base, token = current(load_config(), args.server)
    conversation = None
    print("Chat with the Local AI Server (Ctrl+C to quit).")
    try:
        while True:
            message = input("\nyou> ").strip()
            if not message:
                continue
            print("ai> ", end="", flush=True)
            info = stream_answer(base, token, message, conversation)
            conversation = info.get("conversationId", conversation)
            if "error" in info:
                print("Error:", info["error"]["message"])
    except (KeyboardInterrupt, EOFError):
        print()
    return 0


def cmd_openai(args):
    base, token = current(load_config(), args.server)
    res = _request("POST", base + "/v1/chat/completions",
                   {"model": "local", "messages": [{"role": "user", "content": args.message}], "stream": True}, token=token, stream=True)
    for event, data in sse_events(res):
        if data == "[DONE]":
            break
        chunk = json.loads(data)
        if "error" in chunk:
            print("\nError:", chunk["error"]["message"], file=sys.stderr)
            return 2
        for choice in chunk.get("choices", []):
            print(choice.get("delta", {}).get("content", ""), end="", flush=True)
    print()
    return 0


def main(argv=None):
    p = argparse.ArgumentParser(description="Local AI Server client")
    sub = p.add_subparsers(dest="command", required=True)
    d = sub.add_parser("discover", help="find servers on the local network")
    d.add_argument("--wait", type=float, default=2.0)
    d.set_defaults(func=cmd_discover)
    pr = sub.add_parser("pair", help="pair with a 6-digit code or the QR link")
    pr.add_argument("code")
    pr.add_argument("--name", default=f"{socket.gethostname()} (script)")
    pr.add_argument("--server")
    pr.set_defaults(func=cmd_pair)
    a = sub.add_parser("ask", help="ask one question (streamed)")
    a.add_argument("message")
    a.add_argument("--conversation")
    a.add_argument("--server")
    a.set_defaults(func=cmd_ask)
    c = sub.add_parser("chat", help="interactive chat")
    c.add_argument("--server")
    c.set_defaults(func=cmd_chat)
    o = sub.add_parser("openai", help="ask through the OpenAI-compatible endpoint")
    o.add_argument("message")
    o.add_argument("--server")
    o.set_defaults(func=cmd_openai)
    args = p.parse_args(argv)
    try:
        return args.func(args)
    except ClientError as e:
        print(f"Error: {e.message}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
