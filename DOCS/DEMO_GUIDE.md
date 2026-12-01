# Demo guide (technical walkthrough)

For the classroom script see [UNIVERSITY_DEMO_GUIDE.md](UNIVERSITY_DEMO_GUIDE.md). This page is a developer-level tour that can be run from
one computer in ~10 minutes.

```powershell
# 0. build once
cd DASHBOARD ; npm ci ; npm run build ; cd ..
dotnet publish BACKEND/src/Api -c Release -o artifacts/server

# 1. start the server (prints the dashboard URL with the host key)
dotnet artifacts/server/LocalAiServer.Api.dll
#    or the desktop app: dotnet run --project LOCAL-HUB/src/Hub
```

1. **Dashboard** — open the printed `http://127.0.0.1:47800/admin#key=…`. Overview shows hardware and the runtime state.
2. **Install a model** — AI page › Fast › Download (confirm). Watch engine + model progress; the model starts automatically
   (`runtime.started` in Settings › Audit, accelerator GPU/CPU).
3. **Pair a "phone"** — open `http://<LAN-ip>:47800/` in a second browser (or a phone) and type the 6-digit code from the Devices page, or
   use the CLI:
   ```powershell
   python scripts/localai_client.py discover
   python scripts/localai_client.py pair 123456 --name "Lab PC"     # approve in the dashboard
   python scripts/localai_client.py ask "What is today's date?"
   python scripts/localai_client.py chat
   python scripts/localai_client.py openai "Write a haiku about Wi-Fi"
   ```
4. **Streaming** — `curl -N -X POST http://<ip>:47800/api/chat/stream -H "Authorization: Bearer lai_…" -H "Content-Type: application/json" -d "{\"message\":\"Count to 20\"}"`
   shows `accepted`, `started`, many `token`, `done` events.
5. **Queue** — set *Max concurrent requests* = 1, ask from two clients at once; the second gets `queued {position:1}`; Overview shows
   Running 1 / Waiting 1.
6. **Crash recovery** — Task Manager › end `llama-server.exe` (its path is under `%LOCALAPPDATA%\LocalAIServer\engine`). Within ~4 s the
   runtime is Ready again; Audit shows `runtime.crashed` and `runtime.restarted`.
7. **Security** — `curl http://<ip>:47800/api/me` → 401; `curl http://<ip>:47800/api/admin/overview` → 403; Devices › Revoke → the client
   gets `DEVICE_REVOKED`. `netstat -ano | findstr <engine pid>` shows the engine listening on 127.0.0.1 only.
8. **API docs** — `http://127.0.0.1:47800/swagger`.
9. **Automated proof** — `python tests/e2e/e2e_test.py` (16 steps) and `--offline-sim` (17 steps).
