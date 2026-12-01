# ADR-009: Host-only administration and the Local Hub app

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

The host owner manages models, devices and settings; LAN devices must never reach those functions. A web dashboard on `localhost` is
also reachable by any web page the host user opens (cross-site requests, DNS rebinding). Normal users should never need a terminal.

## Decision

- **Admin API** (`/api/admin/*`) requires all three: a loopback connection, a loopback `Host` header (blocks DNS rebinding), and an
  `X-Admin-Key` header matching `admin.key` (random, in the user's profile folder). The Hub opens the dashboard as
  `http://127.0.0.1:47800/admin#key=…` (fragment: never sent over the network); the dashboard keeps the key in `sessionStorage` and clears
  it from the address bar.
- **Local Hub** (`LOCAL-HUB`, `LocalAIServer.exe`): a WinForms app that hosts the full server in-process (same composition root as the
  console API) and shows status, the pairing QR + 6-digit code, approval prompts, Start/Stop AI and *Open dashboard*. It lives in the
  tray, runs once per user (a second start opens the dashboard), and supports *Start with Windows* (HKCU Run entry). `install.ps1`
  installs it per user (no administrator rights) and requests the firewall rule.

## Alternatives rejected

- *Admin by loopback only* — any local web page could call it.
- *An admin password typed into the dashboard* — more friction than a key the app already holds; same protection on a single-user PC.
- *A Windows service* — needs administrator rights, and Session 0 cannot show the QR / approval UI.
- *Electron / MAUI shell* — a much larger download for a small status window.
