# Local AI Server

**One computer becomes a private AI server for every device on the same Wi-Fi.**

A laptop or desktop runs the language model. Phones, tablets and other computers pair with it by scanning a QR code and then chat with
the model through the browser, a script, or any OpenAI-compatible library. They need no AI hardware of their own, nothing leaves the local
network, and after the model is downloaded it all works **without internet**. **Ollama is not required** — the app manages its own
llama.cpp engine.

![Host dashboard](DOCS/screenshots/dashboard-overview.png)

## How it works — three steps

1. **Install and choose a model.** Start *Local AI Server* on the host. It checks the hardware (CPU, RAM, GPU) and recommends **Fast**,
   **Balanced** or **Best Quality**; you confirm the download (1.3–5.7 GB, verified by SHA-256).
2. **The server starts and shows a QR code.** The built-in llama.cpp engine loads the model on the GPU (or CPU) and listens only on the
   computer itself; the app exposes an authenticated API on the network.
3. **Scan, pair, ask.** A phone scans the QR, the host clicks **Approve**, and answers stream to the phone token by token.

```mermaid
flowchart LR
    P[Phone] --> S
    T[Tablet] --> S
    C[Another PC] --> S
    S["Local AI Server<br/>(authenticated LAN API, queue)"] --> E["llama.cpp engine<br/>127.0.0.1 only"] --> M[("GGUF model")]
```

## Features

- **No Ollama, no terminal:** embedded llama.cpp (Vulkan build: NVIDIA/AMD/Intel Arc GPUs and CPU) downloaded, verified, started,
  supervised and restarted by the app.
- **Hardware detection + recommendation:** CPU, AVX/AVX2/AVX-512, RAM, disk, GPUs and VRAM; models rated Good / Possible / Too large.
- **Model management:** one catalog file; confirm-before-download; progress, cancel, resume, SHA-256 verification, corruption detection,
  repair, remove, switch.
- **QR pairing** with host approval; **per-device tokens** (stored hashed); rename and **revoke** each device.
- **Automatic discovery** via mDNS (`_localai._tcp.local`, `http://local-ai.local:47800`); the QR carries the address as fallback.
- **Streaming chat** (Server-Sent Events) with Stop, conversations, history, and context trimming.
- **The real date/time on every request**, from the host's clock (the model never guesses the date).
- **Request queue:** one generation at a time by default, positions shown, per-device limits.
- **OpenAI-compatible `/v1` API** (authenticated) — use the host from any OpenAI SDK.
- **Host dashboard:** overview (CPU/RAM/GPU, runtime, queue, devices, uptime), AI, devices, test chat, usage metrics, settings, audit
  history, logs.
- **Desktop Local Hub:** tray app with status, QR code and approvals; *Start with Windows*.
- **Works offline** after the download; local-network only by design.

## Architecture

Clean Architecture (.NET 10): **Domain** (rules) ← **Application** (use cases + ports such as `ILocalInferenceRuntime`) ←
**Infrastructure** (llama.cpp process, SQLite, mDNS, hardware, downloads) ← **Api** (HTTP). The desktop **Local Hub** hosts the server
in-process; the **Dashboard** (React) is served by the server.
Details: [DOCS/ARCHITECTURE.md](DOCS/ARCHITECTURE.md) · [DOCS/CLEAN_ARCHITECTURE.md](DOCS/CLEAN_ARCHITECTURE.md) · [ADRs](DOCS/ADR/README.md).

## Setup

**Users:** unzip `LocalAIServer-win-x64.zip` → run `install.ps1` → choose a model → scan the QR. ([INSTALLATION](DOCS/INSTALLATION.md))

**Developers:**

```powershell
cd DASHBOARD ; npm ci ; npm run build ; cd ..      # web apps → BACKEND/src/Api/wwwroot
dotnet run --project LOCAL-HUB/src/Hub              # desktop app (or: dotnet run --project BACKEND/src/Api)
dotnet test LocalAiServer.slnx                      # 114 tests
powershell -ExecutionPolicy Bypass -File scripts/build.ps1   # self-contained package + zip
```

Another computer can use the server with one Python file: `python scripts/localai_client.py pair <code>` then `… ask "Hello"`.

## Demo

Classroom script: [DOCS/UNIVERSITY_DEMO_GUIDE.md](DOCS/UNIVERSITY_DEMO_GUIDE.md). Technical tour: [DOCS/DEMO_GUIDE.md](DOCS/DEMO_GUIDE.md).

Measured on an i7-13650HX / 16 GB / RTX 4060 Laptop GPU with the Fast model: model load ≈ 1.9 s, first token 78–85 ms,
122–130 tokens/s, engine crash recovered in 3.8–4.3 s ([evidence](DOCS/evidence/)).

## Project structure

```
BACKEND/        .NET server: src/{Domain,Application,Infrastructure,Api}, tests/{UnitTests,IntegrationTests}, catalog/models.json
LOCAL-HUB/      LocalAIServer.exe — desktop host app (WinForms) hosting the server
DASHBOARD/      React + TypeScript: device client (/ and /pair) and host dashboard (/admin)
LANDING-PAGE/   static project presentation site
DOCS/           documentation, ADRs, evidence, screenshots, openapi.json
scripts/        Python LAN client; build / install / uninstall (PowerShell)
tests/          real end-to-end test (tests/e2e/e2e_test.py)
```

## Security

Pairing codes are single-use, expire in 5 minutes and limit guessing; every device has its own token, stored only as a SHA-256 hash, and
can be revoked alone; every request after pairing is authenticated; management is reachable only from the host (loopback + Host check +
key); the engine listens on 127.0.0.1 with a per-run key; downloads are pinned by SHA-256; logs never contain secrets. Known limitation:
LAN traffic is plain HTTP (TLS plan documented). [DOCS/SECURITY.md](DOCS/SECURITY.md)

## Technologies

.NET 10 / ASP.NET Core minimal APIs · SQLite (Microsoft.Data.Sqlite) · llama.cpp b12870 (Vulkan) · Qwen3.5 GGUF models · WinForms ·
React 19 + TypeScript + Vite · mDNS/DNS-SD (own implementation) · Server-Sent Events · OpenAPI/Swagger · QRCoder · xUnit · Vitest ·
Playwright · Python 3 (client and E2E).

## Tests

114 .NET tests (81 unit + 33 integration), 6 front-end tests, and a **real end-to-end test** with the real engine and model — 16/16
steps online and 17/17 with the server cut off from the internet. [DOCS/TESTING.md](DOCS/TESTING.md)

## Documentation

[DOCS/README.md](DOCS/README.md) — architecture, local AI, networking, security, pairing, model management, API, installation,
troubleshooting, testing, demo guides, ADRs and the [final implementation report](DOCS/FINAL_IMPLEMENTATION_REPORT.md).
Project site: [LANDING-PAGE/index.html](LANDING-PAGE/index.html).

## University project summary

- **Problem:** capable language models usually run in the cloud (privacy, recurring cost, internet dependency) or on each device (needs
  strong hardware everywhere).
- **Solution:** one sufficiently capable computer serves a private model to nearby devices over the local network.
- **Advantages:** low client hardware requirements, privacy, one shared model, offline operation, central management, low recurring cost,
  device independence.
- **Challenges:** host performance, network latency, security on a shared network, concurrency, model size, hardware compatibility —
  each addressed in the documentation above.

Licence: MIT ([LICENSE](LICENSE)). llama.cpp: MIT. Qwen3.5 models: Apache-2.0.
