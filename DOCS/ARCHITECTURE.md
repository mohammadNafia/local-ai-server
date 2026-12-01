# Architecture

Local AI Server turns one Windows computer (the **host**) into a private AI server for the other devices on the same network. The host
runs the model; phones, tablets and other computers only send text and receive the streamed answer.

## 1. System view

```mermaid
flowchart LR
    subgraph LAN["Home / classroom Wi-Fi (no internet needed)"]
        P["Phone<br/>browser client"]
        T["Tablet<br/>browser client"]
        C["Another PC<br/>Python client / OpenAI SDK"]
    end
    subgraph HOST["Host computer"]
        API["Local AI Server<br/>authenticated API :47800"]
        ENG["llama.cpp engine<br/>127.0.0.1 only"]
        M[("GGUF model<br/>file")]
        DB[("SQLite")]
    end
    P -- "HTTP + device token" --> API
    T -- "HTTP + device token" --> API
    C -- "HTTP + device token" --> API
    API -- "loopback + per-run key" --> ENG
    ENG --> M
    API --> DB
```

The engine is never reachable from the network: it binds `127.0.0.1` on a random port with a random key, and the only way in is the
server's authenticated API.

## 2. Request path inside the host

```mermaid
flowchart TB
    Client["Client device"] --> Auth["Pairing / device-token auth<br/>(DeviceAuthFilter, rate limits)"]
    Auth --> Api["Local API<br/>/api/chat/stream · /v1/chat/completions"]
    Api --> Chat["ChatService<br/>conversation, history, context trimming,<br/>runtime date context"]
    Chat --> Pipe["InferencePipeline<br/>measure, record usage, cancel"]
    Pipe --> Queue["InferenceQueue<br/>FIFO, max concurrent, per-device limit"]
    Queue --> Coord["RuntimeCoordinator<br/>active model, load on demand, crash restart"]
    Coord --> Runtime["ILocalInferenceRuntime → LlamaCppRuntime<br/>process, GPU/CPU choice, SSE parsing"]
    Runtime --> Llama["llama-server.exe (llama.cpp b12870, Vulkan)"]
    Llama --> Gguf["GGUF model (Qwen3.5 Q4_K_M)"]
```

## 3. Components and repository layout

| Folder | What it is | Technology |
|---|---|---|
| `BACKEND/` | The server: Clean Architecture in four projects + tests | .NET 10, ASP.NET Core minimal APIs, SQLite |
| `LOCAL-HUB/` | `LocalAIServer.exe`, the desktop app the host user starts. Hosts the server in-process; tray icon, QR, approvals | .NET 10 WinForms |
| `DASHBOARD/` | Two web apps served by the server: the **device client** (`/`, `/pair`) and the **host dashboard** (`/admin`) | React 19, TypeScript, Vite |
| `LANDING-PAGE/` | Static project presentation site | HTML, CSS |
| `scripts/` | Python LAN client, build / install / uninstall | Python 3 (stdlib), PowerShell |
| `tests/` | Real end-to-end test against the real engine and model | Python 3 |
| `DOCS/` | This documentation, ADRs, evidence, screenshots | Markdown, Mermaid |

Backend projects (dependencies point inward, see [CLEAN_ARCHITECTURE.md](CLEAN_ARCHITECTURE.md)):

```mermaid
flowchart RL
    Api["LocalAiServer.Api<br/>endpoints, auth filters, SSE, composition root"] --> Infra
    Hub["LOCAL-HUB<br/>LocalAIServer.exe"] --> Api
    Infra["LocalAiServer.Infrastructure<br/>SQLite, llama.cpp, mDNS, hardware, downloads, QR, logs"] --> App
    App["LocalAiServer.Application<br/>use cases + ports (interfaces)"] --> Dom["LocalAiServer.Domain<br/>entities + rules"]
```

## 4. Key flows

### 4.1 Pairing

```mermaid
sequenceDiagram
    autonumber
    actor Owner as Host owner
    participant Hub as Local Hub / dashboard
    participant S as Server
    participant D as Phone (client page)
    Hub->>S: open pairing session (POST /api/admin/pairing)
    S-->>Hub: QR url http://192.168.x.x:47800/pair#code=p1.<id>.<secret>, 6-digit code, expiry (5 min)
    D->>D: camera scans QR → browser opens /pair, reads #code, clears it from the address bar
    D->>S: POST /api/pair {code, deviceName, platform}
    S-->>D: 202 {requestId, pollSecret, status: pending}  (session consumed: QR is single-use)
    S-->>Hub: pending request appears ("Ali's phone wants to connect")
    Owner->>Hub: Approve
    Hub->>S: POST /api/admin/pairing-requests/{id}/approve
    loop every 2 s
        D->>S: POST /api/pair/confirm {requestId, pollSecret}
    end
    S-->>D: 200 {deviceId, token: lai_…}  (exactly once; server stores only SHA-256(token))
    D->>D: token saved in localStorage → chat
```

### 4.2 Chat with streaming

```mermaid
sequenceDiagram
    autonumber
    participant D as Device
    participant A as API
    participant C as ChatService
    participant Q as InferenceQueue
    participant R as RuntimeCoordinator / LlamaCppRuntime
    participant L as llama-server (127.0.0.1)
    D->>A: POST /api/chat/stream (Bearer lai_…) {message, conversationId?}
    A->>A: authenticate device (hash lookup, status active)
    A->>C: SendAsync
    C->>R: preflight (model installed? AI started?)
    C->>C: save user message; system = instructions + REAL date/time/zone; trim history to context
    A-->>D: event: accepted {requestId, conversationId}
    C->>Q: enter line
    Q-->>D: event: queued {position} (only if others are running)
    Q->>R: ensure model loaded (load on demand / after crash)
    A-->>D: event: started {loadingModel}
    R->>L: POST /v1/chat/completions stream=true (per-run key)
    loop each token
        L-->>R: data: {delta}
        R-->>D: event: token {text}
    end
    R-->>D: event: done {usage: firstTokenMs, totalMs, tokens, tokens/s}
    C->>C: save assistant message, usage record
```

### 4.3 Model installation

```mermaid
sequenceDiagram
    autonumber
    actor Owner as Host owner
    participant Dash as Dashboard (AI page)
    participant M as ModelService
    participant E as EngineInstaller
    participant V as VerifiedDownloader
    participant Disk as models\ folder
    Dash->>Dash: show "Download 1.3 GB?" (recommendation for this hardware)
    Owner->>Dash: Confirm
    Dash->>M: POST /api/admin/models/fast/install {confirm: true}
    M->>M: disk check (size + 512 MB)
    M->>E: engine installed? else download pinned zip (SHA-256) → extract → record exe hash
    M->>V: download pinned GGUF → .partial (hash while writing, resume with Range)
    loop every 2 s
        Dash->>M: GET /api/admin/models (bytes, %, speed)
    end
    V->>V: exact size + SHA-256 match? (else delete → CHECKSUM_MISMATCH)
    V->>Disk: rename .partial → .gguf, write .verified marker
    M->>M: first model → active → auto-start on GPU/CPU
```

### 4.4 Streaming and cancellation

```mermaid
sequenceDiagram
    participant D as Device
    participant A as API
    participant P as InferencePipeline
    participant L as llama-server
    D->>A: POST /api/chat/stream
    A-->>D: event: accepted {requestId}
    P->>L: stream
    L-->>D: event: token … (many)
    alt user presses Stop
        D->>A: POST /api/chat/{requestId}/cancel (same device only)
    else user closes the page
        D--xA: connection closed → request-aborted token
    end
    A->>P: cancel linked token
    P->>L: HTTP request disposed → llama.cpp stops the slot
    A-->>D: event: error {code: CANCELLED}
    P->>P: partial answer saved (status partial), usage status cancelled
```

## 5. Runtime state machine

```mermaid
stateDiagram-v2
    [*] --> NotInstalled
    NotInstalled --> Starting: install model / start (engine download, SHA-256)
    Starting --> Ready: process healthy + warm-up
    Starting --> Error: LOW_MEMORY / ENGINE_START_FAILED
    Ready --> Stopped: Stop AI / remove model
    Stopped --> Starting: Start AI / first request
    Ready --> Error: process exited (ENGINE_CRASHED)
    Error --> Starting: supervisor restart (≤3 in 10 min) or next request
```

## 6. Data

`%LOCALAPPDATA%\LocalAIServer\` — one application-managed folder:

| Path | Content |
|---|---|
| `data.db` (+ `-wal`) | SQLite: `devices` (token **hashes**), `settings`, `conversations`, `messages`, `audit_events`, `usage_records`, `model_installs`, `server_state` |
| `admin.key` | random host dashboard key |
| `engine\llama.cpp-b12870-vulkan-win-x64\` | the pinned engine + `.verified` (hash of `llama-server.exe`) |
| `models\*.gguf` + `*.gguf.verified` | model files (never in the database) |
| `downloads\` | partial engine download |
| `logs\server-YYYYMMDD.log`, `logs\engine.log` | JSON-lines logs (secrets redacted), engine output after a failure |

## 7. Ports

| Port | Bound to | Purpose |
|---|---|---|
| TCP 47800 | all interfaces (LAN) | the server: client page, dashboard, `/api`, `/v1`, `/swagger` |
| UDP 5353 | multicast 224.0.0.251 | mDNS / DNS-SD discovery |
| TCP random | **127.0.0.1 only** | llama-server (per-run API key) |

## 8. Decisions

See [ADR/](ADR/README.md): embedded runtime (001), Clean Architecture (002), pairing (003), discovery (004), SSE + queue (005), model
management (006), OpenAI compatibility (007), SQLite (008), host-only admin + Local Hub (009).
