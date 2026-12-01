# Final implementation report

Date: 2026-12-01 · Version 1.0.0 · Host used for verification: Windows 11 Pro (build 26300), Intel Core i7-13650HX (20 threads, AVX2),
16 GB RAM, NVIDIA GeForce RTX 4060 Laptop GPU 8 GB + Intel UHD (integrated), Wi-Fi network classed "Public".

## 1. Result in one paragraph

A Windows computer runs a local language model through an embedded, app-managed llama.cpp engine (no Ollama). Other devices on the same
network pair with a single-use QR code approved by the host and then use the model through an authenticated API: a browser client with
streaming chat, a Python client, or any OpenAI-compatible library. It was verified end to end on real hardware with a real model and real
clients, including a client in a separate virtual machine, an engine crash, a full server restart, per-device revocation, mDNS discovery,
and a run with the server cut off from the internet.

## 2. Architecture

Clean Architecture in .NET 10 ([CLEAN_ARCHITECTURE.md](CLEAN_ARCHITECTURE.md), [ARCHITECTURE.md](ARCHITECTURE.md)):

| Layer / component | Content |
|---|---|
| Domain | devices, pairing sessions/requests, conversations, context window, model definitions, hardware profile, model recommender |
| Application | ports (`ILocalInferenceRuntime`, `IDeviceRegistry`, `IModelStore`, `INetworkDiscovery`, `IHardwareInfoProvider`, `IClock`, …) and use cases (pairing, devices, chat, models, runtime coordination, inference pipeline, queue, status) |
| Infrastructure | `LlamaCppRuntime`, `EngineInstaller`, `VerifiedDownloader`, `FileModelStore`, SQLite repositories + migrations, `MdnsDiscovery`, hardware/metrics, tokens, QR, JSON logs |
| Api | minimal APIs: public, device, OpenAI-compatible, host admin; SSE; auth filters; rate limits; security headers; Swagger |
| LOCAL-HUB | `LocalAIServer.exe` (WinForms): hosts the server in-process; tray, QR, approvals, Start/Stop, dashboard, autostart |
| DASHBOARD | React 19 + TypeScript: device client (pairing + chat) and host dashboard (6 pages) |
| LANDING-PAGE | static presentation site |

Nine ADRs record the decisions ([ADR/](ADR/README.md)).

## 3. Technology choices

| Need | Choice | Why |
|---|---|---|
| Server | ASP.NET Core minimal APIs (.NET 10) | fast, cross-cutting features built in (rate limiting, OpenAPI, Kestrel limits), one language with the desktop app |
| Inference | llama.cpp `llama-server` b12870, Vulkan build | ~39 MB, GPU on NVIDIA/AMD/Intel Arc + CPU fallback in one binary, GGUF ecosystem, process isolation |
| Models | Qwen3.5 2B / 4B / 9B GGUF Q4_K_M | Apache-2.0, three clear size tiers, supported by the pinned engine |
| Database | SQLite (WAL) | zero administration, single file |
| Streaming | Server-Sent Events over POST | one-directional token stream, works in every browser via fetch, simple cancel |
| Discovery | own mDNS/DNS-SD responder + QR | OS-native `.local` names, no dependency, QR always works |
| Desktop | WinForms | small, native tray/window, hosts ASP.NET Core in-process |
| Web UI | React + Vite, no UI kit, no CDN | offline-capable, small |
| QR | QRCoder | MIT, SVG + PNG |

## 4. Reference project: findings and what was reused

The reference (`Desktop\Agentic AI Hackathon Iraq`, read only — nothing there was edited, run destructively, committed or pushed) is a
merchant product whose Windows "Local AI Hub" companion runs a built-in llama.cpp engine (its ADR-054). Only the local-AI engineering was
studied: `LocalEngine.cs`, `Hub.cs`, `Program.cs` (pairing, hardware probe) and its LOCAL_AI / ADR documents.

**Engineering concepts reused (re-implemented, renamed and generalised for this project; no business code, branding or catalog naming):**

| Concept | Where here |
|---|---|
| Pinned llama.cpp **Vulkan** build (same CPU kernels + GPU) instead of CPU-only or Ollama; its URL/size/SHA-256 | `catalog/models.json`, ADR-001 |
| Pinned Qwen3.5 GGUF files by repository commit + size + SHA-256 (public facts) | `catalog/models.json` |
| Verified download: hash while streaming, HTTP Range resume, restart if Range ignored, size + hash gate, delete on mismatch, disk headroom | `VerifiedDownloader` |
| "Installed" = file + `.verified` marker; engine marker holds the exe hash for self-repair | `FileModelStore`, `EngineInstaller` |
| Engine on 127.0.0.1 + random port + per-run API key; kill-on-close job object | `LlamaCppRuntime`, `KillOnCloseJob` |
| GPU choice from `--list-devices` (free VRAM ≥ model × 1.2 + 512 MB, integrated never) and LOW_MEMORY gate (× 1.15 + 384 MB) | `LlamaCppRuntime.Choose`, `ModelDefinition` |
| Warm-up generation after load (one-time shader compilation) | `LlamaCppRuntime.WarmUpAsync` |
| **One leading system message** (Qwen templates reject a second one) | `OpenAiEndpoints.ParseMessages`, `ChatService` |
| `cmd`-based self-delete on uninstall; per-user install with HKCU Run/Uninstall | `uninstall.ps1`, `install.ps1`, `Autostart` |
| **The date bug**: the reference pinned a business "today" for demos; here the date is computed from the real host clock on every request and can never be pinned | `RuntimeContextBuilder`, `SystemClock` |

**Rebuilt / new in this project:** Clean Architecture split and ports; LAN server role (the reference companion only dialled *out* to a
cloud server and listened nowhere); QR + approval pairing for LAN devices with hashed per-device tokens; host-only admin boundary; mDNS
discovery; request queue with per-device fairness; SSE protocol and cancellation; OpenAI-compatible API; conversations and context
trimming; hardware recommendation engine (Fast/Balanced/Best by rules); SQLite persistence, audit and usage metrics; dashboard, client,
desktop hub, landing page; all tests and documentation.

**Improved abstractions:** the reference's runtime class mixed downloading, process control and reporting in one 800-line file; here they
are `EngineInstaller`, `VerifiedDownloader`, `FileModelStore`, `LlamaCppRuntime` and `RuntimeCoordinator`, each behind a port.

## 5. Runtime and model

- Engine: llama.cpp b12870 Vulkan win-x64, downloaded by the app (39,466,617 bytes, SHA-256 verified) to
  `%LOCALAPPDATA%\LocalAIServer\engine\`. Ollama is installed on the test machine and was running during all tests; it was never used —
  E2E step 3 proves the serving process is `llama-server.exe` from our data folder, a child of our server, listening on 127.0.0.1 only.
- Model used for verification: **Fast** = Qwen3.5-2B-Q4_K_M.gguf (1,280,835,840 bytes), downloaded by the app through the dashboard flow,
  SHA-256 verified at download and re-verified by every E2E run.
- Placement on this machine: NVIDIA RTX 4060 (Vulkan1); the Intel integrated adapter (Vulkan0) was correctly skipped.

## 6. Networking

Server on TCP 47800 (all interfaces); engine on a random loopback port; mDNS on UDP 5353. The QR carries the best LAN address
(`http://192.168.68.115:47800/pair#code=…`; virtual WSL/Hyper-V/hotspot adapters are excluded). mDNS discovery returned
`Local AI Server._localai._tcp.local @ 192.168.68.115:47800`. Windows Firewall: the Wi-Fi is "Public", so `install.ps1` adds an inbound
rule for `LocalAIServer.exe` (TCP 47800, UDP 5353) after one administrator prompt. [NETWORKING.md](NETWORKING.md)

## 7. Pairing and security

Single-use 5-minute QR sessions (128-bit secret in the URL fragment) and 6-digit codes (5 wrong guesses burn the session; 10 attempts per
minute per address), host approval, poll secret, token delivered once, SHA-256-hashed device tokens, per-device revocation, host-only admin
(loopback + Host header + key), loopback engine with per-run key, body/size/role limits, rate limits, CSP and security headers, pinned
downloads, redacted logs, audit history. Each property has a test ([SECURITY.md](SECURITY.md), [TESTING.md](TESTING.md)).

## 8. Hardware detection

OS, architecture, CPU name, cores, AVX/AVX2/AVX-512, total/free RAM, free disk, GPUs with vendor and VRAM (nvidia-smi + Windows display
registry), integrated-GPU classification. On this machine: class **High**, recommended **Best Quality** (all three models fit the 8 GB
GPU). Rules are unit-tested on synthetic low/medium/high/unsupported/no-AVX2 machines.

## 9. Performance (Fast model, RTX 4060 Laptop GPU)

| Metric | Measured | Source |
|---|---|---|
| Engine + model install | 39 MB + 1.28 GB, once; verification included | first run |
| Model load (process start + warm-up) | 1.87 – 1.90 s | E2E step 3 |
| Time to first token (warm) | 78 – 85 ms | E2E step 5 |
| Generation speed | 122 – 130 tokens/s | E2E step 5 |
| Short answer streaming | 109 token events over 0.82 – 0.86 s | E2E step 6 |
| Two devices at once (concurrency 1) | second request queued at position 1, both completed | E2E step 8 |
| Engine killed → ready again | 3.8 – 4.3 s (incl. 2 s deliberate restart delay) | E2E step 10 |
| Engine process memory | ~1.4 GB working set (weights on GPU) | dashboard |
| Usage summary over the last 2 h (all runs) | 73 requests, avg first token 414 ms, avg total 786 ms; 1 error (the aborted offline attempt before the proxy fix) | E2E step 16 |

Metrics are recorded per request (queue time, load time, first token, total, tokens, tokens/s, status) and shown in Dashboard › Usage.
CPU-only performance was not measured on this machine (the GPU is always chosen); see limitations.

## 10. Tests

| Suite | Result |
|---|---|
| .NET unit tests | **81/81** |
| .NET integration tests (real HTTP + SQLite, scripted runtime) | **33/33** |
| Dashboard unit tests | **6/6** |
| Dashboard live QA (Playwright, desktop + 390×844 phone viewport, real server) | pairing, approval, streamed chat, Stop, history, settings validation, revocation → back to pairing; no console errors |
| **Real E2E** (`tests/e2e/e2e_test.py`) | **16/16** — [evidence](evidence/E2E_RESULTS.md) |
| **Real E2E, offline simulation** (`--offline-sim`) | **17/17** — [evidence](evidence/E2E_RESULTS_OFFLINE_SIM.md) |
| Packaged app smoke test | self-contained `LocalAIServer.exe` from the zip started, loaded the model on the GPU in 1.9 s, served the client page and dashboard; force-killing it also terminated the engine (job object) |

Bugs found and fixed by these tests: conversation titles used the whole message; the 1 MB body limit relied on a Kestrel-only feature;
a failed chat left empty conversations; virtual adapters were advertised; **loopback calls to the engine went through a configured HTTP
proxy** (found by the offline simulation — would have broken every host with a system proxy); the packaged app did not include the web UI
(found by checking the package).

## 11. Offline test

1. Connection audit during inference: only `127.0.0.1` and the private LAN address — no internet peers (E2E step 15).
2. Offline simulation: the server process had all outbound HTTP(S) routed to a dead proxy; a model download failed with
   `DOWNLOAD_FAILED` (proof the internet was unavailable to the app) and every LAN step passed (17/17).
3. **Physical disconnection was not performed** in the development session (it would have cut the session's own connection). It is step 12
   of the [classroom demo](UNIVERSITY_DEMO_GUIDE.md).

## 12. Other devices

| Client | Verified how |
|---|---|
| Python client, second process on the host via the LAN address | E2E steps 4–8, 10–16 |
| Python client inside **WSL 2** (separate Linux VM, own IP 192.168.15.241) pairing with the QR link and chatting | E2E step 9 (the host saw the connection NAT-ed to its own address) |
| Browser client in a phone-sized viewport (Chromium, 390×844) | dashboard QA (screenshots `client-*.png`) |
| Host browser (dashboard + host chat) | dashboard QA |
| **Physical phone over Wi-Fi** | **not performed** — needs the firewall rule from `install.ps1` (administrator approval) on this Public-profile network; covered by the classroom demo |

## 13. Known limitations

1. LAN traffic is plain HTTP (tokens and text readable by someone sniffing the Wi-Fi); TLS with a QR-carried fingerprint is planned.
2. Device tokens do not expire automatically (manual revocation).
3. Built-in engine for Windows x64 only; no macOS/Linux/ARM host packages.
4. Not measured: CPU-only hosts, AMD/Intel Arc GPUs, 8 GB machines, physical phones, physical internet disconnection, more than two
   simultaneous devices.
5. mDNS has no name-conflict probing; browsers cannot browse DNS-SD (phones use the QR).
6. Token counts for trimming are estimates (no tokenizer in the server).
7. One model in memory at a time; switching models reloads the engine.
8. The package is not code-signed (SmartScreen warning); the firewall rule needs administrator approval once.
9. No automatic update check (by design: no required internet endpoint).

## 14. Screenshots

`DOCS/screenshots/`: `hub-window.png` (desktop app with QR), `dashboard-overview.png`, `dashboard-ai.png`, `dashboard-devices.png`,
`dashboard-chat.png`, `dashboard-usage.png`, `dashboard-settings.png`, `dashboard-audit.png`, `dashboard-mobile.png`, `client-pair.png`,
`client-waiting.png`, `client-chat.png`, `client-revoked.png`, `landing-desktop.png`, `landing-mobile.png`.

## 15. Future improvements

HTTPS with certificate fingerprint in the QR and a native mobile client that pins it; token lifetimes and per-device quotas; a tokenizer
endpoint for exact context trimming; multiple models loaded at once on large GPUs; speculative decoding; embeddings and RAG over local
documents; voice input/output; an MSI/MSIX installer with code signing; macOS/Linux hosts (another catalog engine entry); a Windows service
mode with the Hub as a client; admin roles for several hosts; Prometheus-style metrics export.
