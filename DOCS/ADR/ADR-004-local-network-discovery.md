# ADR-004: Local network discovery

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

Users must not type IP addresses. Phones and laptops on the same Wi-Fi should find the server automatically, and everything must work with
no internet and no DNS server other than the home router.

## Decision

- An **mDNS / DNS-SD responder** written from scratch (`MdnsDiscovery`, RFC 6762/6763; UDP 5353, group 224.0.0.251). It advertises:
  - `_localai._tcp.local` PTR → `<Server Name>._localai._tcp.local`;
  - SRV (port 47800, target `local-ai.local`) and TXT (`v`, `api=/api`, `openai=/v1`, `pair=required` — never secrets);
  - `local-ai.local` A records for the host's LAN IPv4 addresses.
- Queries from ports other than 5353 get **legacy unicast** replies (RFC 6762 §6.7), so simple clients (the Python client, scripts) can
  discover without binding port 5353. Two announcements at start, goodbye packets (TTL 0) at stop. Malformed packets are ignored (parser
  bounds every count and pointer).
- **QR fallback (primary for phones):** the QR contains the host's best LAN address, so scanning works even where mDNS is blocked.
- LAN address choice: up, non-loopback IPv4; adapters with a default gateway only, when one exists; virtual adapters (Hyper-V, WSL, VPN,
  hotspot) are dropped; link-local skipped.

## Alternatives rejected

- *A library (e.g. Makaretu.Dns.Multicast)* — the needed surface is small; writing it is educational and avoids an unmaintained dependency.
- *SSDP/UPnP* — heavier (XML), more often disabled on routers.
- *UDP broadcast with a custom protocol* — no OS integration: browsers resolve `.local` names but cannot speak a custom protocol.
- *Cloud rendezvous* — violates the local-only requirement.

## Consequences

- `http://local-ai.local:47800` works where the client OS resolves `.local` names (Windows 10+, macOS, iOS, Linux with Avahi, recent
  Android). Browsers cannot *browse* DNS-SD services, so phones use the QR; apps and scripts can browse.
- No name-conflict probing: two servers on one LAN would both claim `local-ai.local` (instance names differ). Documented limitation.
- Windows Firewall must allow inbound UDP 5353 for the app on Public networks; `install.ps1` adds the rule.
