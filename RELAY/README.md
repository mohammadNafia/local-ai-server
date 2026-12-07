# Local AI Server — cloud

Everything except the AI runs in the cloud. The AI model is downloaded to, and runs on, each owner's own computer.

| Address | What |
|---|---|
| `/` | landing page (`LANDING-PAGE/`) |
| `/app`, `/pair` | device app: type the pairing key (or scan the QR), then chat |
| `/admin` | owner dashboard: opened with the computer's private link |
| `/DOCS/…`, `/README.md` | documentation |
| `/h/<computer id>/api/…`, `/h/<computer id>/v1/…` | API gateway to one computer (OpenAI-compatible under `/v1`) |
| `POST /api/resolve` | pairing key → computer id (rate-limited) |
| `/_lai/health` | health check |

```
Phone (anywhere) ──https──▶ Cloud (Railway) ◀──wss, outbound── Owner's PC ──▶ 127.0.0.1:47800 ──▶ llama.cpp + model
```

## How a computer joins

Every installation of Local AI Server connects to the default cloud on its own: no account, no router setup. On first start it creates
a random host secret (`host.key` in its data folder). The cloud derives the computer's public id from that secret, so nobody can
attach as someone else's computer. The pairing key on the computer's screen is published to the cloud. A phone that types the key
is routed to that computer, and the owner still presses **Approve** on it.

The owner manages the computer from anywhere through the tray menu: **Open online dashboard** or **Copy online dashboard link**. The
link carries the computer's admin key in the URL fragment, which the browser never sends to the cloud. Remote management can be
switched off in Settings.

## Deploy (Railway)

The service builds `RELAY/Dockerfile` with the **repository root** as its build context. The Dockerfile builds the dashboard and copies
the landing page and the docs. From the repository root:

```
railway up --service relay
```

Optional variable: `HOST_JOIN_TOKEN`. When it is set, only computers that know it can join. Each such computer enters it in
Settings → Internet access → Use another cloud. A self-hosted cloud is set the same way, under "Cloud address".

## Security notes

- TLS (https and wss) runs between phone and cloud and between computer and cloud. The cloud sees requests in plain form, so only
  use a cloud you trust (your own deployment).
- The cloud stores nothing: no chats, devices or tokens. Pairing keys are held in memory for their 5 minutes.
- Device tokens, single-use pairing keys (8 characters, 5 minutes, 5 wrong tries) and host approval work as on the LAN. Key lookups
  are rate-limited per address. Rate limits and audit on the computer see each device's real address.
- Management through the cloud needs the computer's admin key and the owner's permission (on by default).

## Owner accounts (online dashboard)

The online dashboard (`/admin`) has sign-in: an owner creates an account, opens "Open online dashboard" from the Miles app once, and
saves that computer to the account; after that the computer is managed from any browser by signing in. Phones are unchanged (pairing key).
Code: [accounts.js](accounts.js).

| Variable | Purpose |
|---|---|
| `DATABASE_URL` | Postgres for accounts, sessions and saved computers (tables are created on start). Without it, accounts live in memory only. |
| `ACCOUNT_SECRET` | 32+ random characters. Encrypts each saved computer's dashboard key (AES-256-GCM). Changing it makes saved computers ask to be re-added. |
| `SEED_DEMO_ACCOUNTS` | `0` turns off the demo accounts in [seed/demo-accounts.json](seed/demo-accounts.json) (created once if missing; their computers are fake and offline). |

Security: passwords are hashed with scrypt; the session is a random 256-bit token in an `HttpOnly; SameSite=Lax` cookie stored only as a
SHA-256 hash; every account call and every account-authorised dashboard call must carry `X-Miles-Account: 1` (a cross-site page cannot add
it); sign-in is rate-limited per network and per email; a computer is only saved after the key is checked with that computer.

## Windows download

The image builds `Miles-Setup.exe` from the same source (see the `win` stage in the Dockerfile) and serves it at `/download/windows`;
`/download/info.json` gives its size and SHA-256 for the landing page.
