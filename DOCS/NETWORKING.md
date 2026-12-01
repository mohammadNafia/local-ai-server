# Networking

## Topology

```
                 Wi-Fi router (no internet required)
          ┌──────────────┼──────────────┬───────────────┐
     Host PC          Phone          Tablet        Another PC
 192.168.68.115    192.168.68.x    192.168.68.y   192.168.68.z
 :47800 (TCP)  ◄── HTTP + device token ───────────────────┘
 :5353 (UDP mDNS)
 127.0.0.1:<random>  llama-server (never on the LAN)
```

| What | Where | Notes |
|---|---|---|
| Server | `0.0.0.0:47800` (TCP) | client page `/`, `/pair`; dashboard `/admin` (host only); `/api`; `/v1`; `/swagger` |
| Discovery | UDP 5353, group 224.0.0.251 | `_localai._tcp.local`, `local-ai.local` |
| Engine | `127.0.0.1:<random>` | per-run API key; not reachable from other machines |

Port, data folder and LAN mode come from `appsettings.json` (`LocalAiServer:Port`, `ListenOnLan`) or environment variables `LAI_PORT`,
`LAI_DATA_DIR`, `LAI_LOOPBACK_ONLY=1` (development/tests).

## How a device finds the host (no typing)

1. **QR code (phones, tablets).** The Hub window and the dashboard show a QR with the host's best LAN address:
   `http://192.168.68.115:47800/pair#code=…`. The camera app opens it in the browser; nothing to type.
2. **mDNS / DNS-SD (apps, scripts, other PCs).** `python scripts/localai_client.py discover` sends a legacy-unicast query for
   `_localai._tcp.local` and lists every server with its addresses, port and TXT data.
3. **Name.** `http://local-ai.local:47800` where the client OS resolves `.local` names (Windows 10+, macOS, iOS, Linux/Avahi, recent
   Android).
4. **Advanced:** the IP address is shown in the Hub window and the dashboard for manual entry.

Which address goes in the QR: the first up, non-loopback IPv4 of an adapter **with a default gateway**; virtual adapters (WSL, Hyper-V,
VPN, mobile hotspot/ICS) and link-local addresses are excluded when a real one exists (`NetworkInfo`).

## mDNS details (`MdnsDiscovery`)

- Answers `PTR _localai._tcp.local`, `PTR _services._dns-sd._udp.local`, SRV/TXT for the instance, `A local-ai.local`.
- TXT: `v=<version>`, `api=/api`, `openai=/v1|off`, `pair=required` (never secrets).
- Legacy unicast (query source port ≠ 5353): reply sent to the sender, query id echoed, question included, TTL ≤ 10, no cache-flush bit.
- QU bit: reply unicast to the sender. Otherwise: multicast on every LAN interface.
- Announces twice at start; sends goodbye (TTL 0) at stop; restarts when the server name, discovery switch or OpenAI switch changes.
- Packets are parsed defensively (bounded counts, pointer-loop guard); malformed packets are ignored (unit-tested).

Verified: `discover` from the host found `Local AI Server._localai._tcp.local @ 192.168.68.115:47800` (E2E step 14).

## Windows Firewall

On a network marked **Public** (the Windows default for new Wi-Fi), inbound connections are blocked unless the program is allowed.

- `scripts/install.ps1` adds two rules for `LocalAIServer.exe` (TCP 47800, UDP 5353), asking for administrator approval once.
- Without the rule, Windows shows its own *Allow access* prompt the first time the app listens: choose **Allow** (both private and public
  if you use it on a public-profile network).
- Development runs through `dotnet LocalAiServer.Api.dll` use the .NET Host rule that the .NET installer created.

Check from another device: open `http://<host-ip>:47800/api/info` — it must show `{"name":…,"pairingRequired":true,…}`.

## Offline operation

Internet is needed only to **download** the engine (39 MB) and models. Everything else is local:

- the web client and dashboard are served by the host (no CDNs, fonts or analytics);
- discovery is mDNS on the LAN; pairing, auth, chat, metrics and the database are local;
- the engine is a local process; the model is a local file.

Evidence:

1. **Connection audit** (E2E step 15): every TCP peer of the server and engine processes during inference was loopback or private LAN
   (`127.0.0.1`, `192.168.68.115`).
2. **Offline simulation** (`python tests/e2e/e2e_test.py --offline-sim`, `DOCS/evidence/E2E_RESULTS_OFFLINE_SIM.md`): the server process was
   started with all outbound HTTP(S) routed to a dead proxy. A model download then failed with `DOWNLOAD_FAILED` (proving the internet was
   cut for the app) while all 16 LAN steps passed: pairing, streaming, OpenAI API, two devices, WSL client, crash recovery, restart,
   revocation, discovery. **17/17.**
3. **Physical test** (unplug the router's uplink / airplane-mode-with-Wi-Fi) is part of the classroom demo
   ([UNIVERSITY_DEMO_GUIDE.md](UNIVERSITY_DEMO_GUIDE.md)); it could not be performed from the development session because it would have cut
   the session's own connection.

The offline simulation also found a real bug: loopback calls to the engine went through the configured proxy. They now never use a proxy.

## Latency notes

A token event is a few dozen bytes; on Wi-Fi the network adds milliseconds, while generation takes ~7 ms per token on the GPU. The queue,
not the network, dominates when several devices ask at once.
