# University demo guide (classroom, ~12 minutes)

**Story:** Mohammed installs Local AI Server on his laptop. It checks the hardware and recommends a model, he downloads it and the server
starts. A QR code appears; a friend scans it with a phone on the same Wi-Fi, Mohammed approves, the phone asks a question, the laptop does
the inference, and the answer streams back. Then the internet is disconnected — and it still works.

## Before class (the day before, with internet)

1. Laptop on AC power. Install the package (`install.ps1`) and **accept the firewall prompt** (essential: classroom/new Wi-Fi networks are
   usually "Public" in Windows).
2. Download the model you will demo (**Fast** is safest: 1.3 GB, answers in about a second on most laptops). Ask it one question so the
   GPU warm-up is done.
3. Bring your own Wi-Fi: a small router or a phone hotspot **without** client isolation. University Wi-Fi usually blocks device-to-device
   traffic. Connect the laptop and one or two phones to it.
4. Check from a phone: `http://<laptop-ip>:47800/api/info` shows the server name. Rename the server in Settings (e.g. "Classroom AI").
5. In Dashboard › Devices, revoke old test devices so the list is clean. Keep `DOCS/screenshots/` and the landing page open as a backup.

## Live demo

| # | Do | Say / show |
|---|---|---|
| 1 | Show the slide or `LANDING-PAGE/index.html` Problem section | Models usually run in the cloud or on each device. Here one computer serves everyone nearby, privately. |
| 2 | Open **Local AI Server** from the Start menu | A normal desktop app: no terminal, no Ollama, no ports to type. |
| 3 | **Open dashboard** › **AI** | Hardware check: CPU, RAM, GPU detected; the recommendation (Fast / Balanced / Best Quality). *Advanced* shows the GGUF file, quantization and SHA-256. |
| 4 | (Optional, if internet) start downloading another model; show progress and **Cancel** | Downloads are explicit, resumable and checksum-verified. |
| 5 | **Overview** | Server online, model loaded on the GPU/CPU, queue, devices, uptime. |
| 6 | Back in the app window | The QR code and 6-digit code (valid 5 minutes, single use). |
| 7 | Friend scans the QR with the phone camera → **Pair** | The phone opened the client page served by the laptop. |
| 8 | Laptop shows *"Friend's phone wants to connect"* → **Approve** | Nobody can use the AI without the owner's approval; each device gets its own key. |
| 9 | Phone asks: *"What is today's date?"* | Streams token by token; the date is correct because the server tells the model the real date on every request. |
| 10 | Phone asks something longer; show **Stop** | Cancellation; partial answers are kept. |
| 11 | (Optional) second phone pairs and both ask at once | Dashboard Overview shows Running 1 / Waiting 1: the queue protects the laptop. |
| 12 | **Disconnect the internet**: unplug the router's WAN cable or turn off the hotspot's mobile data (keep Wi-Fi on) | Phone asks again → still works. Everything is local. |
| 13 | Dashboard › **Usage** | First-token time, tokens per second, requests per device. |
| 14 | Dashboard › **Devices** › **Revoke** the friend's phone | The phone returns to the pairing screen immediately. |
| 15 | (Optional) laptop terminal: `python scripts/localai_client.py openai "Hello"` | The same server works as an OpenAI-compatible API for programs. |

## If something goes wrong

- Phone cannot load the page → firewall or client isolation (see [TROUBLESHOOTING.md](TROUBLESHOOTING.md)); fall back to the host's own
  browser: `http://127.0.0.1:47800/` and the dashboard's **Chat** page.
- Code expired → **New code**.
- Slow answers → switch to **Fast** on the AI page.
- Show the recorded evidence: `DOCS/evidence/E2E_RESULTS.md` (16/16) and `E2E_RESULTS_OFFLINE_SIM.md` (17/17).

## Questions the panel may ask

- *Why not just Ollama?* → [ADR-001](ADR/ADR-001-embedded-local-inference-runtime.md): one app, no second install; we control binding,
  verification and lifecycle; the engine is never exposed on the network.
- *How is it secured?* → [SECURITY.md](SECURITY.md): single-use pairing, per-device hashed tokens, host-only admin, loopback engine, rate
  limits; known limitation: plain HTTP on the LAN (TLS plan documented).
- *What if 10 students ask at once?* → the queue (one generation at a time by default, positions shown, per-device limits).
- *How is the architecture organised?* → [CLEAN_ARCHITECTURE.md](CLEAN_ARCHITECTURE.md): Domain / Application / Infrastructure / Api,
  ports such as `ILocalInferenceRuntime`, 114 automated tests.
