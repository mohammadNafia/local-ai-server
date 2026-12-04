# Local AI Server — internet relay

Lets a phone **anywhere** (for example in Baghdad) use the AI on a host PC **anywhere else** (for example in the USA) with only the
pairing code. No router or port-forwarding setup is needed: the PC connects **out** to this relay and keeps that connection open.

```
Phone (Baghdad) ──https──▶ Relay (Railway) ◀──wss (outbound)── Host PC (USA) ──▶ 127.0.0.1:47800 ──▶ llama.cpp
```

The relay stores nothing and runs no AI. Pairing, approval, device tokens and the model all stay on the PC. Management pages
(`/admin`, `/api/admin`) are never forwarded.

## Deploy on Railway

(This project's relay: service `relay` in Railway project `local-ai-relay`, deployed from this repo with root directory `/RELAY`.)

1. Create a project and a service from this `RELAY/` folder (`railway up` from inside it, or connect the repo and set the root
   directory to `RELAY`). Railway detects Node and runs `npm start`.
2. Set the variable **`RELAY_SECRET`** to a long random value (at least 24 characters). The relay refuses to start without it.
3. Under *Networking*, generate a public domain, e.g. `https://my-relay.up.railway.app`.
4. Check it: `https://my-relay.up.railway.app/_lai/health` → `{"ok":true,"hostConnected":false}`.

## Connect the host PC

Dashboard → **Settings → Internet access**: turn it on, paste the relay address and the same secret, **Save**. The status turns
*Connected* and `hostConnected` becomes `true`. From then on the QR code and pairing code point at the relay address, and the server is
**internet-only**: devices on the local network are refused unless they come through the relay.

## Pair a phone

On the phone open the relay address, tap *enter a code*, type the 6-digit pairing code shown on the PC, and press **Approve** on the PC
(or scan the QR code). Answers stream token by token as before.

## Security notes

- TLS (https) runs between the phone and Railway, and between the PC and Railway (wss). The relay itself sees the traffic in plain form,
  so run your own relay. Do not use a relay operated by someone else.
- Device tokens, single-use pairing codes (5 minutes, 5 wrong tries) and host approval apply exactly as on the LAN. Rate limits and
  the audit history see each device's real internet address.
- Only the PC holding `RELAY_SECRET` can attach to the relay. If a second PC connects with it, that PC replaces the first.
- Requests the relay forwards carry a per-run key on the PC. Without that key they are treated as coming from a remote device, never as
  the host.
