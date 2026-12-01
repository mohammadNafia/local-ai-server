# LOCAL-HUB — the desktop application

`LocalAIServer.exe` is what the host user installs and starts. It hosts the complete server **in-process** (the same composition root as
`BACKEND/src/Api`), so there is no terminal, no service and nothing else to install.

![Hub window](../DOCS/screenshots/hub-window.png)

| Responsibility | Where |
|---|---|
| Start/stop the server, single instance per user, tray icon, "keep running when the window is closed" | `src/Hub/Program.cs`, `HubForm.cs` |
| Status: online, AI state (model, GPU/CPU), devices, address | `HubForm.RefreshAsync` |
| QR code + 6-digit code (shared with the dashboard), countdown, "New code" | `HubForm.NewTicketAsync` |
| Approve / deny pairing requests, tray notification | `HubForm.RenderApprovals` |
| Start / Stop AI, Choose a model → dashboard | `HubForm.StartStopAsync` |
| Open dashboard with the host key | `LocalAiServerApp.DashboardUrl` |
| Start with Windows (HKCU Run, `--minimized`) | `Autostart` |
| Hardware detection, runtime install/management, model downloads, recovery, logs, diagnostics | the hosted server (`BACKEND/src/Infrastructure`) |

Why the runtime management lives in `BACKEND/src/Infrastructure` and not here: Clean Architecture places implementations of ports such as
`ILocalInferenceRuntime` and `IHardwareInfoProvider` in Infrastructure; the Hub is the *host process and UI* for them
([ADR-009](../DOCS/ADR/ADR-009-host-admin-boundary-and-local-hub.md)).

Run from source: `dotnet run --project LOCAL-HUB/src/Hub` (build `DASHBOARD` first).
Package: `scripts/build.ps1` → `artifacts/LocalAIServer/` (self-contained win-x64) + zip with `install.ps1` / `uninstall.ps1`.

**Updates architecture.** The app version is reported by `/api/info` and the TXT record; the catalog is versioned with the app. An update
replaces `%LOCALAPPDATA%\Programs\LocalAIServer` (re-run `install.ps1` from a newer package); data in `%LOCALAPPDATA%\LocalAIServer` is
kept and migrated by the numbered SQLite migrations at the next start. Automatic update checks are future work (they would need an
internet endpoint, which the core product deliberately does not depend on).
