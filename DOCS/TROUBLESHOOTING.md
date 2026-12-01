# Troubleshooting

Logs: `%LOCALAPPDATA%\LocalAIServer\logs\server-YYYYMMDD.log` (JSON lines; also Dashboard › Settings › Logs). After an engine failure the
engine's own last lines are in `logs\engine.log`. The audit history (Settings › Audit) shows pairing, device, model and runtime events.

| Symptom | Likely cause | What to do |
|---|---|---|
| Phone cannot open the QR link (times out) | Windows Firewall blocks inbound connections (network is "Public") | Run `install.ps1` again and accept the administrator prompt, or allow `LocalAIServer.exe` in *Windows Defender Firewall › Allow an app*. Test: `http://<host-ip>:47800/api/info` from the phone. |
| Phone and PC are on the same Wi-Fi but still no connection | Guest network / "AP isolation" / client isolation on the router | Use the main Wi-Fi, or disable client isolation; university networks often isolate clients — use a hotspot or a home router for the demo. |
| QR shows an address like 172.x or 192.168.0.1 | The PC's real network has no gateway (e.g. offline router) so a virtual adapter was chosen | Connect the PC to the same Wi-Fi as the phones; the QR then uses that adapter. |
| `local-ai.local` does not resolve | Client OS without mDNS name resolution, or multicast blocked | Use the QR code or the IP address shown in the window. |
| "This pairing code has expired" | QR older than 5 minutes or already used by another device | Press **New code** (each QR pairs one device). |
| "Too many attempts" | 10 pairing attempts/min from this device or 5 wrong 6-digit codes | Wait a minute; use the QR or a new code. |
| Phone returns to the pairing screen | The host revoked the device (or the data folder was deleted) | Pair again. |
| "No AI model is installed yet" | No model downloaded | Dashboard › AI › choose a model › Download. |
| "The AI is not running" | Host pressed Stop AI | Start AI in the window or the dashboard. |
| "This computer does not have enough available memory for this model" (`LOW_MEMORY`) | Free RAM below what the model needs on the CPU | Close programs, choose **Fast**, or use a GPU with enough VRAM. |
| "Model verification failed. Repair the download?" | File changed or download damaged | AI page › **Repair** (re-downloads). |
| Download fails | No internet, proxy, or not enough disk | Check connection and free space (model + 512 MB); press Download again — it resumes. |
| "The AI engine could not start" | Antivirus quarantined `llama-server.exe`, or a broken GPU driver | The engine is re-verified and re-downloaded automatically on the next start; if a GPU driver is the problem, enable **Settings › Force CPU**. |
| First answer after installing is slow | One-time GPU shader compilation | Done during the model warm-up; later answers are fast. |
| Answers are slow on a laptop without GPU | CPU inference | Use **Fast**; keep concurrency at 1. |
| "The AI server is busy right now" (`QUEUE_FULL`) | More waiting requests than the queue allows | Wait, or raise *Max queued requests* in Settings. |
| "You already have questions waiting" | This device already has 2 requests in line | Wait for them to finish (or Stop one). |
| Dashboard says "Open the dashboard from the Local AI Server app" | Opened `/admin` without the host key, or from another device | Use the window's **Open dashboard** button on the host. |
| Port 47800 in use | Another copy is running (console + desktop app) | Quit the other one (tray › Quit) or set `LAI_PORT`. |
| Ollama is installed too | Not a problem | Local AI Server never uses or touches Ollama. |

Health check from the host: `GET http://127.0.0.1:47800/api/health`. Full status: Dashboard › Overview.
