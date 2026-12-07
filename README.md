<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="DOCS/assets/miles-logo-dark.svg">
    <img src="DOCS/assets/miles-logo-light.svg" alt="Miles" width="520">
  </picture>
</p>

<h1 align="center">Miles: a private AI server on your own computer</h1>

<p align="center">
  Miles turns the laptop or desktop you already own into a private AI. Your phone, tablet or another computer pairs with an
  8-character key and talks to it <b>from the next room or from another country</b>. The model runs only on your computer.
</p>

<p align="center">
  <a href="https://relay-production-30f8d091.up.railway.app"><img alt="Live site" src="https://img.shields.io/badge/live-site-FF5B24?style=flat"></a>
  <a href="https://relay-production-30f8d091.up.railway.app/download/windows"><img alt="Download for Windows" src="https://img.shields.io/badge/download-Windows%2010%2F11-0078D4?logo=windows&logoColor=white"></a>
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white">
  <img alt="React 19 + TypeScript" src="https://img.shields.io/badge/React%2019-TypeScript-3178C6?logo=typescript&logoColor=white">
  <img alt="llama.cpp b12870" src="https://img.shields.io/badge/llama.cpp-b12870%20Vulkan-555555">
  <img alt="Tests" src="https://img.shields.io/badge/tests-132%20passing-2EA44F">
  <img alt="Languages" src="https://img.shields.io/badge/UI-English%20%7C%20%D8%A7%D9%84%D8%B9%D8%B1%D8%A8%D9%8A%D8%A9-10202F">
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-D95319"></a>
  <img alt="Last commit" src="https://img.shields.io/github/last-commit/mohammadNafia/local-ai-server?color=2EA44F">
</p>

<p align="center">
  <a href="https://relay-production-30f8d091.up.railway.app"><b>Website</b></a> ·
  <a href="https://relay-production-30f8d091.up.railway.app/download/windows"><b>Download</b></a> ·
  <a href="https://relay-production-30f8d091.up.railway.app/app"><b>Open the app</b></a> ·
  <a href="DOCS/README.md"><b>Documentation</b></a> ·
  <a href="DOCS/FINAL_IMPLEMENTATION_REPORT.md"><b>Final report</b></a>
</p>

<p align="center">
  <img src="LANDING-PAGE/assets/shots/overview-en.webp" alt="The Miles host dashboard: AI running on the GPU, paired devices, speed, queue and hardware" width="900">
</p>

University project: Al-Nahrain University, Department of AI and Robotics Engineering.

---

## Contents

- [Why Miles](#why-miles)
- [How it works](#how-it-works)
- [Features](#features)
- [Screenshots](#screenshots)
- [Quick start](#quick-start)
- [Use it from code (OpenAI-compatible)](#use-it-from-code-openai-compatible)
- [Models](#models)
- [Architecture](#architecture)
- [Security](#security)
- [Measured performance](#measured-performance)
- [Tests](#tests)
- [Developer setup](#developer-setup)
- [Deploying the cloud](#deploying-the-cloud)
- [Project structure](#project-structure)
- [Technology](#technology)
- [Documentation](#documentation)
- [Limitations and future work](#limitations-and-future-work)
- [License](#license)

---

## Why Miles

Capable language models usually run in one of two places:

| Option | Problem |
|---|---|
| **In the cloud** | Every question leaves your hands, you pay per use or per month, and nothing works without the provider. |
| **On each device** | A phone or an older laptop cannot run a good model at a useful speed. |

Many homes, labs and offices already have **one computer with enough memory or a graphics card**. Miles makes that computer the AI for
every other device you own:

- **Private:** the model and your chat history stay on your computer. The cloud part only passes traffic along. It runs no model and
  keeps no chats.
- **No subscription:** open models, downloaded once and verified.
- **Use it from anywhere:** your phone on mobile data in another city reaches your PC at home. You do not need the same Wi-Fi.
- **Nothing to install on phones:** any browser works.
- **English and Arabic** throughout, with a proper right-to-left layout.

## How it works

```mermaid
flowchart LR
    subgraph Anywhere["Anywhere: any network"]
        P["📱 Phone"]
        T["Tablet"]
        L["💻 Another computer<br/>(browser, Python, OpenAI SDK)"]
    end
    subgraph Cloud["Miles cloud (Railway)"]
        R["Relay + API gateway<br/>site · device app · dashboard<br/><i>no model, no chats stored</i>"]
    end
    subgraph Home["Your computer"]
        S["Miles server<br/>auth · queue · per-device keys"]
        E["llama.cpp engine<br/>127.0.0.1 only"]
        M[("GGUF model")]
    end
    P -- HTTPS --> R
    T -- HTTPS --> R
    L -- HTTPS --> R
    S -- "WSS, outbound only" --> R
    S --> E --> M
```

1. **Install Miles on the computer.** One file, `Miles-Setup.exe`. It installs itself, checks the processor, memory and graphics
   card, and recommends a model.
2. **Download a model.** The download starts only after you confirm the size and the free space. It shows real progress, can pause and
   resume, and checks the SHA-256 at the end.
3. **Pair a device.** Open the site on a phone and type the 8-character key shown on the computer, or scan the QR code. The owner
   presses **Approve**.
4. **Ask.** The request travels through the cloud to your computer. The model answers on your GPU or CPU, and the answer streams back
   word by word.

The computer **dials out** to the cloud, so there is no router setup, no port forwarding and no public IP. If you turn internet access
off in Settings, Miles works on the local network only, and it works without any internet once the model is downloaded.

```mermaid
sequenceDiagram
    autonumber
    participant Phone
    participant Cloud as Miles cloud
    participant PC as Your computer
    PC->>Cloud: connect (outbound WSS) and publish pairing key K7Q4-MX2P
    Phone->>Cloud: POST /api/resolve {key}
    Cloud-->>Phone: computer id
    Phone->>PC: pair request (through the cloud)
    PC-->>PC: owner presses Approve
    PC-->>Phone: device token (stored on the PC only as a SHA-256 hash)
    Phone->>PC: chat request + token
    PC-->>Phone: answer streamed token by token (SSE)
```

## Features

**On the computer (Windows app)**
- One self-installing file with a desktop icon and an optional *Start with Windows* setting. A tray icon shows status, the QR code and
  approval requests.
- **Embedded llama.cpp** (Vulkan build: NVIDIA, AMD and Intel Arc GPUs, plus CPU). Miles downloads, verifies, starts, supervises and
  restarts it. You do not need Ollama or a terminal.
- **Hardware detection:** CPU, AVX/AVX2/AVX-512, RAM, disk, GPUs and VRAM. Each model is rated *Good*, *Possible* or *Too large*.
- **Recommendations that explain themselves:** the best model for chat, for coding and for fast replies, with the numbers behind each
  choice.
- **Model library:** search by name or use, filter by size, provider and hardware, and search Hugging Face live.
- **Uses what you already have:** finds models from Ollama, LM Studio and folders you choose. It reads them in place and never moves or
  deletes them.

**For every device**
- **Pairing from anywhere** with an 8-character key or a QR code, plus the owner's approval.
- **A separate key for each device.** You can rename or revoke one device without affecting the others.
- **Streaming chat** with Stop, conversations, history and automatic context trimming.
- **A fair queue:** one generation at a time by default. Waiting devices see their place in line, and each device can hold at most two
  places.
- **The real date and time** from the host's clock go with every request, so the model never guesses today's date.
- **OpenAI-compatible `/v1` API:** use your computer from any OpenAI SDK or tool.

**For the owner**
- **Host dashboard:** overview (CPU, RAM, GPU, engine, queue, devices, uptime), models, devices, test chat, usage metrics, settings,
  audit history and logs.
- **Online dashboard with accounts:** sign in from any browser and manage the computers saved to your account.
- **Arabic and English** in the device app, the dashboard and the website.

## Screenshots

All screenshots come from the running app (Qwen3.5 2B on an RTX 4060 laptop). None are mock-ups.

| Models: recommendations with reasons | Devices: QR or key, approve, revoke |
|---|---|
| <img src="LANDING-PAGE/assets/shots/models-en.webp" alt="Models page"> | <img src="LANDING-PAGE/assets/shots/devices-en.webp" alt="Devices page"> |
| **Chat: answered by your own GPU** | **Usage: speed, first-word time, waiting time** |
| <img src="LANDING-PAGE/assets/shots/chat-en.webp" alt="Chat page"> | <img src="LANDING-PAGE/assets/shots/usage-en.webp" alt="Usage page"> |

<p align="center">
  <img src="LANDING-PAGE/assets/shots/phone-pair-en.webp" alt="Phone: type the pairing key" width="260">
  &nbsp;&nbsp;
  <img src="LANDING-PAGE/assets/shots/phone-chat-en.webp" alt="Phone: chat with the computer" width="260">
  &nbsp;&nbsp;
  <img src="LANDING-PAGE/assets/shots/chat-ar.webp" alt="The dashboard in Arabic" width="380">
</p>
<p align="center"><sub>Phone: pair, then ask · the dashboard in Arabic</sub></p>

## Quick start

### On the computer that will run the AI
1. Download **[Miles-Setup.exe](https://relay-production-30f8d091.up.railway.app/download/windows)** (Windows 10/11, x64). The website
   shows its size and SHA-256 next to the button.
2. Open it and choose **Yes**. It installs itself, adds a desktop icon and opens.
   > The app is not code-signed yet. If Windows shows *"Windows protected your PC"*, click **More info → Run anyway**.
3. Pick a recommended model and confirm the download.
4. When the model is ready, the AI starts by itself and the window shows a QR code and a pairing key.

### On a phone, tablet or another computer
1. Open **[the app](https://relay-production-30f8d091.up.railway.app/app)** in any browser, on any network.
2. Type the pairing key (or scan the QR code) and wait for the owner to press **Approve** on the computer.
3. Ask anything. The device keeps its key, so you pair only once.

### Manage from anywhere
Use **Open online dashboard** in the tray menu once, sign in, and save the computer to your account. After that you can manage it from
any browser at [`/admin`](https://relay-production-30f8d091.up.railway.app/admin).

## Use it from code (OpenAI-compatible)

Any OpenAI-compatible client works with a paired device's key:

```python
# pip install openai
from openai import OpenAI

client = OpenAI(
    base_url="https://relay-production-30f8d091.up.railway.app/h/<computer id>/v1",
    api_key="lai_…",            # this device's key, from pairing
)
reply = client.chat.completions.create(
    model="local",
    messages=[{"role": "user", "content": "Hello!"}],
)
print(reply.choices[0].message.content)
```

You can also use the dependency-free Python client: `python scripts/localai_client.py pair <key>`, then `… ask "Hello"`.
Every endpoint, the SSE events and the status codes are in [DOCS/API.md](DOCS/API.md) and [DOCS/openapi.json](DOCS/openapi.json).

## Models

Each catalog entry is pinned to an exact file, size and SHA-256 ([`BACKEND/catalog/models.json`](BACKEND/catalog/models.json)). A file
that fails the check is deleted, never loaded.

| Model | Base | Good for | Download | RAM (min · recommended) | License |
|---|---|---|---|---|---|
| **Fast** | Qwen3.5 2B Q4_K_M | quick answers on almost any PC | 1.28 GB | 4 · 8 GB | Apache-2.0 |
| **Balanced** | Qwen3.5 4B Q4_K_M | everyday writing and reasoning | 2.74 GB | 8 · 16 GB | Apache-2.0 |
| **Best Quality** | Qwen3.5 9B Q4_K_M | the most capable answers | 5.68 GB | 12 · 24 GB | Apache-2.0 |
| Coder Lite | Qwen2.5-Coder 1.5B | coding | 1.12 GB | 4 · 8 GB | Apache-2.0 |
| Coder | Qwen2.5-Coder 7B | coding | 4.68 GB | 10 · 20 GB | Apache-2.0 |
| Llama 3.2 3B | Llama 3.2 3B | chat, writing | 2.02 GB | 6 · 12 GB | Llama 3.2 Community |
| Phi-4 mini | Phi-4 mini 3.8B | chat, reasoning | 2.49 GB | 8 · 16 GB | MIT |

Beyond the catalog, Miles can search Hugging Face and use GGUF models that you already have from Ollama, LM Studio or your own folders.
Details: [DOCS/MODEL_MANAGEMENT.md](DOCS/MODEL_MANAGEMENT.md) · [DOCS/LOCAL_AI.md](DOCS/LOCAL_AI.md).

## Architecture

The backend follows **Clean Architecture** on .NET 10. Dependencies point inward only:

```mermaid
flowchart RL
    API["<b>Api</b><br/>HTTP endpoints, SSE, OpenAPI"] --> INF
    INF["<b>Infrastructure</b><br/>llama.cpp process · SQLite · mDNS<br/>hardware · downloads · relay tunnel"] --> APP
    APP["<b>Application</b><br/>use cases + ports<br/>(e.g. ILocalInferenceRuntime)"] --> DOM
    DOM["<b>Domain</b><br/>rules: devices, pairing,<br/>chat, usage, hardware"]
```

| Component | What it is |
|---|---|
| **BACKEND** | The server that runs on the owner's PC: authenticated API, request queue, model manager and engine supervisor. |
| **LOCAL-HUB** | `Miles-Setup.exe`, a WinForms tray app that hosts the server in-process and installs itself. |
| **DASHBOARD** | React + TypeScript: the device app (`/app`, `/pair`) and the host dashboard (`/admin`). |
| **RELAY** | Node.js cloud on Railway: website, web apps, API gateway and an outbound WebSocket tunnel to each computer, plus owner accounts (Postgres). |
| **LANDING-PAGE** | The static project website and brand guide. |

Read more: [ARCHITECTURE.md](DOCS/ARCHITECTURE.md) · [CLEAN_ARCHITECTURE.md](DOCS/CLEAN_ARCHITECTURE.md) ·
[NETWORKING.md](DOCS/NETWORKING.md) · [Architecture decision records](DOCS/ADR/README.md).

## Security

| Control | How |
|---|---|
| Short-lived pairing | Keys and QR codes work once, expire in 5 minutes and are rate-limited (5 wrong tries). The owner approves every device. |
| One key per device | Random 256-bit tokens, stored only as SHA-256 hashes. Revoking one device never affects another. |
| Owner-only management | The dashboard needs a key that only the computer's app holds. The online link carries it in the URL fragment, which browsers never send to the server. |
| Engine on loopback | llama.cpp binds to `127.0.0.1` with a fresh random key on every start, so no network can reach it directly. |
| Verified downloads | The engine and models are pinned by URL, exact size and SHA-256. |
| No impersonation | Each computer's public id is derived from its own secret `host.key`, so nobody can attach as someone else's computer. |
| Encrypted transport | HTTPS between device and cloud, WSS between computer and cloud. Logs never contain secrets. |

Known limitations: the cloud relays requests in plain form inside TLS, so use a deployment you trust (you can self-host it). In
local-network-only mode, devices use plain HTTP on a trusted Wi-Fi. Full threat model: [DOCS/SECURITY.md](DOCS/SECURITY.md).

## Measured performance

From the recorded end-to-end runs on the development laptop: Intel Core i7-13650HX, 16 GB RAM, NVIDIA RTX 4060 Laptop GPU (8 GB),
Qwen3.5 2B Q4_K_M, Windows 11.

| Metric | Result |
|---|---|
| Generation speed | **122–130 tokens/s** |
| Time to first token | **78–85 ms** |
| Model load (GPU) | **1.9 s** |
| Engine crash → back online | **3.8–4.3 s** |
| End-to-end test steps | **16/16** online · **17/17** with the PC cut off from the internet |

Evidence: [E2E_RESULTS.md](DOCS/evidence/E2E_RESULTS.md) · [E2E_RESULTS_OFFLINE_SIM.md](DOCS/evidence/E2E_RESULTS_OFFLINE_SIM.md).

## Tests

| Suite | Count | What it proves |
|---|---|---|
| .NET unit tests (xUnit) | 91 | domain rules, pairing, tokens, queue, recommendations, catalog, settings |
| .NET integration tests | 41 | the real HTTP API: pairing flow, auth, revoke, streaming, admin boundary |
| Front-end tests (Vitest) | ✓ | model logic, translations, shared helpers |
| Real end-to-end test (Python) | 16 + 17 steps | the real engine and model, online and offline |

```powershell
dotnet test LocalAiServer.slnx          # 132 passed, 0 failed
cd DASHBOARD ; npm test                 # front-end tests
python tests/e2e/e2e_test.py            # end-to-end, needs a running server and model
```

Details: [DOCS/TESTING.md](DOCS/TESTING.md).

## Developer setup

**Requirements:** Windows 10/11 x64, [.NET 10 SDK](https://dotnet.microsoft.com/), Node.js 22+, Python 3 (for the client and E2E test).

```powershell
git clone https://github.com/mohammadNafia/local-ai-server.git
cd local-ai-server

cd DASHBOARD ; npm ci ; npm run build ; cd ..        # web apps → BACKEND/src/Api/wwwroot
dotnet run --project LOCAL-HUB/src/Hub                # the desktop app (or: dotnet run --project BACKEND/src/Api)
dotnet test LocalAiServer.slnx                        # all .NET tests
powershell -ExecutionPolicy Bypass -File scripts/build.ps1   # self-contained package + zip
```

Configuration, data folders and packaging: [DOCS/INSTALLATION.md](DOCS/INSTALLATION.md). Common problems: [DOCS/TROUBLESHOOTING.md](DOCS/TROUBLESHOOTING.md).

## Deploying the cloud

The cloud is one Docker image ([`RELAY/Dockerfile`](RELAY/Dockerfile)) built with the repository root as its context. It builds the web
apps, builds `Miles-Setup.exe` from the same source, and serves the site, the apps, the docs and the API gateway.

```bash
railway up --service relay
```

| Variable | Purpose |
|---|---|
| `DATABASE_URL` | Postgres for owner accounts, sessions and saved computers. Without it, accounts live in memory. |
| `ACCOUNT_SECRET` | 32+ random characters. Encrypts each saved computer's dashboard key (AES-256-GCM). |
| `HOST_JOIN_TOKEN` | Optional. When set, only computers that know it can join. |

The cloud stores no chats, devices or device tokens. Pairing keys stay in memory for their 5 minutes. See [RELAY/README.md](RELAY/README.md).

## Project structure

```
BACKEND/        .NET server: src/{Domain,Application,Infrastructure,Api}, tests/{UnitTests,IntegrationTests}, catalog/models.json
LOCAL-HUB/      Miles-Setup.exe: the Windows tray app that hosts the server and installs itself
DASHBOARD/      React + TypeScript: device app (/app, /pair) and host dashboard (/admin), English and Arabic
RELAY/          Node.js cloud: website, web apps, API gateway, tunnel to each computer, owner accounts
LANDING-PAGE/   project website (index.html) and brand guide (brand.html)
DOCS/           documentation, ADRs, evidence, screenshots, openapi.json, logo
scripts/        Python client; build / install / uninstall (PowerShell)
tests/          real end-to-end test (tests/e2e/e2e_test.py)
```

## Technology

| Area | Stack |
|---|---|
| Backend | .NET 10, ASP.NET Core minimal APIs, Clean Architecture |
| Inference | llama.cpp `llama-server` b12870 (Vulkan, Windows x64), GGUF models |
| Storage | SQLite (WAL) on the computer; Postgres in the cloud for accounts |
| Streaming | Server-Sent Events; OpenAI-compatible `/v1` |
| Cloud | Node.js relay on Railway, WebSocket tunnel, Docker |
| Host app | Windows Forms tray app hosting the server in-process |
| Web apps | React 19 + TypeScript + Vite, English and Arabic (RTL), Phosphor icons |
| Discovery | QR codes, mDNS / DNS-SD (own implementation) |
| Testing | xUnit, Vitest, Playwright, Python end-to-end test |

## Documentation

| Document | For |
|---|---|
| [DOCS/README.md](DOCS/README.md) | index of all documentation |
| [ARCHITECTURE.md](DOCS/ARCHITECTURE.md) | components, request path, sequence diagrams, state machine |
| [LOCAL_AI.md](DOCS/LOCAL_AI.md) | the embedded engine, hardware detection, recommendations |
| [NETWORKING.md](DOCS/NETWORKING.md) | cloud tunnel, ports, discovery, offline mode |
| [SECURITY.md](DOCS/SECURITY.md) | threats, controls, the tests that prove them, limitations |
| [DEVICE_PAIRING.md](DOCS/DEVICE_PAIRING.md) | the pairing protocol, rules and errors |
| [MODEL_MANAGEMENT.md](DOCS/MODEL_MANAGEMENT.md) | catalog, download, verify, repair, remove |
| [API.md](DOCS/API.md) | every endpoint, SSE events, OpenAI compatibility |
| [INSTALLATION.md](DOCS/INSTALLATION.md) · [TROUBLESHOOTING.md](DOCS/TROUBLESHOOTING.md) | setup and fixes |
| [UNIVERSITY_DEMO_GUIDE.md](DOCS/UNIVERSITY_DEMO_GUIDE.md) · [DEMO_GUIDE.md](DOCS/DEMO_GUIDE.md) | classroom and technical demos |
| [FINAL_IMPLEMENTATION_REPORT.md](DOCS/FINAL_IMPLEMENTATION_REPORT.md) | decisions, results, limitations, future work |
| [Brand guide](https://relay-production-30f8d091.up.railway.app/brand) | the Miles identity: mark, colours, type |

## Limitations and future work

- The host app is Windows-only today. macOS and Linux hosts are planned.
- The installer is not code-signed yet, so Windows SmartScreen shows a warning.
- The cloud can read requests in transit (TLS ends at the relay). End-to-end encryption between device and computer is future work.
- One generation at a time by default. Loading several models at once on large GPUs, embeddings and RAG over local documents, and voice
  are future work ([final report, section 15](DOCS/FINAL_IMPLEMENTATION_REPORT.md)).
- Answer quality depends on the model your hardware can run.

## License

Released under the [MIT License](LICENSE).
Third-party: llama.cpp (MIT) · Qwen3.5 and Qwen2.5-Coder (Apache-2.0) · Llama 3.2 (Llama 3.2 Community License) · Phi-4 mini (MIT) ·
IBM Plex Sans Arabic (SIL OFL) · Phosphor Icons (MIT).

<p align="center"><sub>Made with care at Al-Nahrain University · <b>Miles</b>, your computer's AI wherever you go.</sub></p>
