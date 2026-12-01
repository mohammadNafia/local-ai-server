# Device pairing

Decision record: [ADR-003](ADR/ADR-003-device-pairing-and-authentication.md). Security analysis: [SECURITY.md](SECURITY.md).

## What the user does

**Host:** open Local AI Server. The window already shows a QR code and a 6-digit code (also on the dashboard's *Devices* page).

**Phone / tablet:**
1. Scan the QR with the camera → the browser opens the Local AI Server page.
2. The device name is suggested ("Android phone", "iPhone", "Windows PC"); change it if you like → **Pair**.
3. "Waiting for the host to approve…"

**Host:** the window (and a tray notification) says *"Ali's phone" (android, 192.168.68.23) wants to connect* → **Approve**.

**Phone:** opens the chat. The device stays paired (token in the browser's storage) until the host revokes it.

**No camera:** open `http://<host-address>:47800` (shown in the Hub window, or `http://local-ai.local:47800`) and type the 6-digit code.

**Another PC / script:** `python scripts/localai_client.py pair 123456` (discovers the host via mDNS) or
`python scripts/localai_client.py pair "<the QR link>"`.

## Protocol

| Step | Request | Response |
|---|---|---|
| Host opens/refreshes the QR | `POST /api/admin/pairing` (`?forceNew=true` for "New code") | `{sessionId, url, manualCode, expiresAt, qrSvg, serverUrls}` |
| Device claims | `POST /api/pair {code, deviceName, platform}` | `202 {requestId, pollSecret, status:"pending", expiresAt}` |
| Host lists / decides | `GET /api/admin/pairing-requests`, `POST …/{id}/approve` or `…/deny` | `200` |
| Device polls | `POST /api/pair/confirm {requestId, pollSecret}` | `202 {status:"pending"}` → `200 {status:"paired", deviceId, token, deviceName, serverName}` |

`code` is either the QR link code `p1.<sessionId>.<secret>` or the 6-digit manual code.

## Rules

| Rule | Value | Where |
|---|---|---|
| Session lifetime | 5 minutes | `PairingService.SessionLifetime` |
| Uses per session | 1 (the first valid claim consumes it; the window shows a fresh QR) | `PairingSession.Consume` |
| Wrong 6-digit codes before the session is burned | 5 | `PairingSession.MaxFailedAttempts` |
| Claims per minute per address | 10 | `RateLimits.Pairing` |
| Approval window after a claim | 5 minutes | `PairingRequest.ApprovalWindow` |
| Token delivery | once, with the poll secret | `PairingService.ConfirmAsync` |
| Auto-approve | off by default (Settings) | `ServerSettings.AutoApprovePairing` |

Sessions and requests are in memory only: restarting the server invalidates any QR on screen (devices already paired are unaffected).

## Errors the device can see

| Code | HTTP | Message |
|---|---|---|
| `PAIRING_CODE_INVALID` | 400 | That pairing code is not valid. Ask the server owner for a new QR code. |
| `PAIRING_EXPIRED` | 410 | This pairing code has expired. Ask the server owner for a new QR code. |
| `PAIRING_DENIED` | 403 | The server owner declined this device. |
| `TOO_MANY_ATTEMPTS` | 429 | Too many attempts. Wait a minute and try again. |

## Managing devices (host)

Dashboard → **Devices**: name, platform, status, last seen, last address.

- **Rename** — `PATCH /api/admin/devices/{id} {displayName}`.
- **Revoke** — `DELETE /api/admin/devices/{id}`. Immediate; the device's next request gets `401 DEVICE_REVOKED` and the client page returns
  to pairing with "This device was removed by the server owner." Other devices are unaffected.
- **Reconnect** — a paired device reconnects automatically after the host restarts (its token is persistent; verified in E2E step 11). A
  revoked device pairs again with a new QR and receives a new identity.

Every pairing event is in the audit history (Settings → Audit).
