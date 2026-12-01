# Security

## Assets and threats

| Asset | Threat | Main control |
|---|---|---|
| The host's GPU/CPU (the model) | random LAN users, abuse | pairing + per-device tokens, queue limits, rate limits |
| Paired devices' conversations | other devices reading them | per-device ownership checks (404 for others) |
| Management (models, devices, settings) | LAN devices, malicious web pages on the host | host-only admin API (loopback + Host check + key) |
| The engine | direct access bypassing auth | loopback binding + per-run key |
| Device tokens | theft from disk/logs, brute force | SHA-256 at rest, 256-bit entropy, log redaction |
| Pairing | guessing, reuse, photographing the QR | single-use, 5-minute sessions, attempt limits, approval |
| Model/engine files | tampering, corrupted downloads | pinned SHA-256, verified markers, self-repair |

## Controls

### Authentication and authorization
- **Every** `/api/*` device route and every `/v1/*` route requires `Authorization: Bearer lai_…`; no unauthenticated route reaches the
  model (integration tests `Device_routes_reject_unpaired_clients`, `Chat_is_rejected_without_authentication`; E2E step 13).
- Tokens: `lai_` + 32 random bytes (OS CSPRNG). Stored as SHA-256 only; looked up by hash; never logged (redaction regex as a safety net;
  test `Tokens_and_secrets_are_never_stored_in_plain_text` scans the raw database, WAL and logs).
- Malformed and unknown tokens get the same `401 UNAUTHORIZED` (no oracle); a revoked device gets `401 DEVICE_REVOKED` so its app can send
  the user back to pairing.
- Revocation is per device and immediate (next request). Revoking A never affects B (unit + integration + E2E step 12).
- Conversations and requests are scoped to the device; other devices receive 404 for their ids, including cancel.

### Pairing ([DEVICE_PAIRING.md](DEVICE_PAIRING.md))
- QR link secret: 128 bits; 6-digit code: 1 in 10⁶ per guess, **5 wrong codes burn the session**, plus **10 attempts/min per address**.
- Sessions expire after 5 minutes and are single-use; only the newest session is valid.
- The token is delivered once, only to the holder of the private poll secret, after host approval (or the host-enabled auto-approve).

### Host administration ([ADR-009](ADR/ADR-009-host-admin-boundary-and-local-hub.md))
- `/api/admin/*` requires a loopback connection **and** a loopback `Host` header (DNS-rebinding defence) **and** `X-Admin-Key`.
- The key is random, stored in the user's profile; passed to the browser in the URL fragment (never sent on the network), kept in
  `sessionStorage`, removed from the address bar. A device token is not an admin credential (test `Admin_api_is_host_only`).

### Engine isolation
- `--host 127.0.0.1`, random port, random per-run `--api-key`, `--no-webui`. E2E step 3 checks the process listens on 127.0.0.1 only;
  step 13 checks the port is closed on the LAN address and returns 401 on loopback without the key.
- Kill-on-close job object: the engine cannot outlive the server. Uninstall stops only an engine whose path is inside our data folder.

### Input handling and resource limits
- Request bodies > 1 MB → 413 (checked on `Content-Length` for every host; Kestrel also enforces chunked bodies). Headers ≤ 32 KB.
- Chat message ≤ 8,000 characters; OpenAI ≤ 200 messages / 200,000 characters / context-window check; temperature 0–2.
- Malformed JSON → 400 without internals; unexpected errors → 500 without stack traces (logged server-side).
- Queue: bounded line, per-device places, concurrency cap → the host cannot be flooded into freezing; `LOW_MEMORY` refuses to load a model
  that does not fit.
- Rate limits per address: pairing 10/min, confirm 120/min, device API token bucket (burst 120, 20/s).
- mDNS parser bounds every record count and name pointer; malformed packets are dropped.
- Catalog validation: https URLs only, 64-hex SHA-256, bare `.gguf` file names (no path traversal).

### Browser hardening
`Content-Security-Policy: default-src 'self'; script-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'`,
`X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `Cross-Origin-Opener-Policy: same-origin`.
Model output is rendered as text by React (never as HTML); the QR SVG is shown through an `<img>` data URL.

### Supply chain
Engine and models are pinned by URL + size + SHA-256 in one reviewed file; anything else is refused. The engine executable's hash is
re-checked after a failed start.

### Logging and audit
Structured JSON logs never contain tokens, keys or pairing secrets (by design, plus regex redaction). The audit history records pairing
(started/requested/approved/denied/failed), device paired/renamed/revoked, authentication failures (throttled per address and reason),
model install/verify/corrupt/remove/select, runtime start/stop/crash/restart, engine install, settings changes, server start/stop.
Chat content is never written to logs or the audit history.

## Known limitations (honest)

1. **Plain HTTP on the LAN.** Device tokens and chat text travel unencrypted on the Wi-Fi. Someone who can sniff the Wi-Fi (an open
   network, or a malicious member of a WPA2-Personal network) could capture a token. Mitigations today: use a private, encrypted Wi-Fi;
   revoke devices you no longer use; tokens are per device. **Plan:** HTTPS with a self-signed certificate whose fingerprint is carried in
   the QR, verified by native clients; browsers would need the certificate installed once (they cannot pin a fingerprint).
2. Bearer tokens do not expire on their own (revocation is manual). A configurable token lifetime is a small extension.
3. The admin key protects against other users' web pages, not against malware already running as the same Windows user (which could read
   any of the user's files anyway).
4. No name-conflict probing in mDNS (two servers on one network both answer `local-ai.local`).
5. Replay of a captured device token is possible until revocation (consequence of 1).
6. The packaged app is not code-signed: Windows SmartScreen shows "unknown publisher".
