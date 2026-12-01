# ADR-003: Device pairing and authentication

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

Anyone on the same Wi-Fi can send HTTP requests to the host. The model must be usable only by devices the host owner allowed, each device
must be revocable on its own, and pairing must be as easy as scanning a QR code. A QR code may be photographed by someone else, so it must
not contain a permanent secret.

## Decision

1. **Pairing session** (host: *Pair a device*, or simply the QR in the Hub window): a random 128-bit **link secret** (in the QR) and a
   random **6-digit code** (for typing). Only SHA-256 hashes are kept, in memory. A session lives **5 minutes**, is **single-use**
   (consumed by the first valid claim) and is **burned after 5 wrong 6-digit codes**. A new session closes older ones. The Hub window and
   the dashboard share the open session.
2. **QR content:** `http://<host-LAN-ip>:47800/pair#code=p1.<sessionId>.<secret>` — the client page, with the code in the URL *fragment*,
   which browsers never send to servers or put in Referer headers.
3. **Claim** `POST /api/pair {code, deviceName, platform}` → a pairing request id + a private **poll secret** (hash stored).
4. **Approval** by the host in the Hub window or dashboard (or automatically when the host enabled *auto-approve*).
5. **Confirm** `POST /api/pair/confirm {requestId, pollSecret}` → `pending` until approved, then the **device token exactly once**.
6. **Device token:** `lai_` + 256 random bits. Stored as SHA-256 only (`devices.token_hash`, unique index). Every device/OpenAI request
   sends `Authorization: Bearer lai_…`. Revocation flips the device's status; its next request gets `401 DEVICE_REVOKED` and the client
   returns to pairing. Other devices are unaffected (separate tokens).
7. **Rate limits:** `/api/pair` 10/min per address; confirm 120/min; device API token bucket (burst 120, 20/s).

## Alternatives rejected

- *Shared server password* — cannot revoke one device; ends up written on a whiteboard.
- *Permanent API key in the QR* — anyone who photographs the screen gets permanent access.
- *JWT* — self-contained tokens cannot be revoked without a deny-list; a database lookup is needed anyway.
- *bcrypt/argon2 for token hashes* — designed for low-entropy passwords; for 256-bit random tokens SHA-256 is sufficient and allows lookup by
  hash.
- *Mutual TLS / certificate pinning* — phone browsers cannot trust a self-signed certificate without warnings (see SECURITY.md).

## Consequences

- Pairing a phone: scan → (name prefilled) → *Pair* → host approves → chat. Nothing is typed on the host.
- Replay: link codes, manual codes and confirmations are single-use. Device tokens are bearer credentials and rely on the LAN's
  confidentiality (plain HTTP) — a documented limitation with a TLS plan in SECURITY.md.
