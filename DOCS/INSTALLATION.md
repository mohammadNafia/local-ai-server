# Installation

## For users (the host computer)

Requirements: Windows 10/11 **x64**, 8 GB RAM or more (4 GB minimum for the Fast model), ~2–7 GB free disk for a model, Wi-Fi or
Ethernet. A graphics card (NVIDIA, AMD or Intel Arc) is used automatically when present. **No Ollama, Python or .NET installation is
needed.**

1. Unzip `LocalAIServer-win-x64.zip`.
2. Right-click `install.ps1` → **Run with PowerShell**. It installs to `%LOCALAPPDATA%\Programs\LocalAIServer` (no administrator rights),
   adds Start-menu and Desktop shortcuts and a Settings › Apps entry, and asks Windows once for permission to add the firewall rule that lets
   phones connect. Then it starts the app.
3. The **Local AI Server** window opens. Click **Choose a model** → the dashboard's AI page recommends Fast / Balanced / Best Quality for
   this computer → **Download** → confirm the size. The engine (39 MB) and the model download with progress and are verified.
4. When the model is ready the AI starts by itself. The window shows a QR code: scan it with a phone on the same Wi-Fi, tap **Pair**, then
   click **Approve** on the computer.

Optional: Dashboard › Settings › *Start with Windows*.

Uninstall: Settings › Apps › Local AI Server › Uninstall (keeps models and devices), or `uninstall.ps1 -RemoveData` to delete everything.

Offline classrooms: build the package with `-BundleEngine` (below) and copy the model file + its `.verified` marker from a machine that
already downloaded it into `%LOCALAPPDATA%\LocalAIServer\models\` — the app verifies the size; run **Verify** on the AI page to re-hash it.

## For developers

Prerequisites: .NET SDK 10, Node.js 20+ (built with 24), Python 3.9+ (client and E2E only), Git.

```powershell
git clone <repo> ; cd "local ai system"

# 1. dashboard → BACKEND/src/Api/wwwroot
cd DASHBOARD ; npm ci ; npm run build ; cd ..

# 2. run the server (console) — prints the dashboard URL with the host key
dotnet run --project BACKEND/src/Api
#    or the desktop app
dotnet run --project LOCAL-HUB/src/Hub

# 3. tests
dotnet test LocalAiServer.slnx            # 81 unit + 33 integration
cd DASHBOARD ; npm test ; cd ..           # 6 front-end tests
dotnet publish BACKEND/src/Api -c Release -o artifacts/server
python tests/e2e/e2e_test.py              # real end-to-end (downloads the Fast model the first time)

# 4. package
powershell -ExecutionPolicy Bypass -File scripts/build.ps1 [-BundleEngine] [-SkipTests]
#    → artifacts/LocalAIServer-win-x64.zip (self-contained, includes install.ps1 / uninstall.ps1)
```

Configuration (`BACKEND/src/Api/appsettings.json` or environment):

| Setting | Env var | Default |
|---|---|---|
| `LocalAiServer:Port` | `LAI_PORT` | 47800 |
| `LocalAiServer:DataDirectory` | `LAI_DATA_DIR` | `%LOCALAPPDATA%\LocalAIServer` |
| `LocalAiServer:ListenOnLan` | `LAI_LOOPBACK_ONLY=1` → false | true |
| `LocalAiServer:DiscoveryHostName` | — | `local-ai` |

Everything else (server name, concurrency, context size, auto-approve, discovery, OpenAI API, force CPU, system prompt) is in the dashboard
Settings and stored in SQLite.

Dashboard development with hot reload: `cd DASHBOARD ; npm run dev` (proxies `/api`, `/v1`, `/swagger` to `127.0.0.1:47800`).
