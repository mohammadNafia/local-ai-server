# DASHBOARD — device client and host dashboard

One React + TypeScript + Vite build with two pages, served by the backend from `wwwroot`:

| Page | URL | Who uses it | Auth |
|---|---|---|---|
| `index.html` — device client | `/`, `/pair` | phones, tablets, other PCs on the LAN | device token (`Authorization: Bearer …`) from pairing, kept in `localStorage` |
| `admin.html` — host dashboard | `/admin`, `/admin/<page>` | the host computer only | `X-Admin-Key` (arrives once as `#key=…` from the Local AI Server app, kept in `sessionStorage`) |

No UI library, no CDN, no web fonts: everything works offline on a local network. Icons come from one set,
[Phosphor](https://phosphoricons.com) (`@phosphor-icons/react`, MIT), imported only through `src/shared/icons.tsx`: *regular* by default,
*bold* for emphasis, *fill* for the active item.

## Structure

```text
DASHBOARD/
├── index.html, admin.html     # the two entry pages
├── vite.config.ts             # multi-page build → ../BACKEND/src/Api/wwwroot, dev proxy → :47800
└── src/
    ├── shared/
    │   ├── api.ts             # fetch wrapper; every error is {error:{code,message}} → ApiError
    │   ├── sse.ts             # incremental SSE parser + streamChat() (fetch + ReadableStream)
    │   ├── format.ts          # safe minimal markdown → plain data (paragraphs, lists, code, bold)
    │   ├── Message.tsx        # renders that data with React (escaped; no innerHTML)
    │   ├── Chat.tsx           # chat UI shared by the client and the host test chat
    │   ├── util.ts            # bytes / time formatting
    │   ├── styles.css         # the one stylesheet (light + prefers-color-scheme dark)
    │   └── shared.test.ts     # vitest: SSE parser + formatter safety
    ├── client/                # pairing (QR fragment or 6-digit code) → approval wait → chat
    └── admin/
        ├── AdminApp.tsx       # shell, left nav, key handling, "open from the app" screen
        ├── adminApi.ts        # admin fetch + usePoll()
        ├── Confirm.tsx        # in-page confirmation dialog
        └── pages/             # Overview, AI, Devices, Chat, Usage, Settings
```

## Run

```bash
npm install
npm run dev        # http://localhost:5173 (proxies /api, /v1, /openapi, /swagger to http://127.0.0.1:47800)
npm run build      # typecheck + build into ../BACKEND/src/Api/wwwroot (the API copies it to its output)
npm test           # vitest
```

In dev, open `http://localhost:5173/admin.html#key=<contents of %LOCALAPPDATA%\LocalAIServer\admin.key>`.

## Screens and the API routes they use

| Screen | Routes |
|---|---|
| Client · pairing | `POST /api/pair`, `POST /api/pair/confirm` (polled every 2 s) |
| Client · chat | `GET /api/server` (5 s), `GET/POST /api/conversations`, `GET/DELETE /api/conversations/{id}`, `POST /api/conversations/{id}/clear`, `POST /api/chat/stream` (SSE), `POST /api/chat/{requestId}/cancel` |
| Overview | `GET /api/admin/overview` (2 s) |
| AI | `GET /api/admin/models` (1.5 s), `POST /api/admin/models/{id}/install｜cancel｜verify｜repair｜select`, `DELETE /api/admin/models/{id}`, `POST /api/admin/runtime/start｜stop` |
| Devices | `POST /api/admin/pairing` (open session; `?forceNew=true` for "New code"), `GET /api/admin/pairing/{sessionId}`, `GET /api/admin/pairing-requests` (2 s), `POST /api/admin/pairing-requests/{id}/approve｜deny`, `GET /api/admin/devices`, `PATCH｜DELETE /api/admin/devices/{id}` |
| Chat (host) | `GET /api/admin/chat/conversations(/{id})`, `DELETE …/{id}`, `POST /api/admin/chat/stream`, `POST /api/admin/chat/{requestId}/cancel` |
| Usage | `GET /api/admin/usage?hours=1｜24｜168`, `GET /api/admin/devices` (names) |
| Settings | `GET/PUT /api/admin/settings`, `GET /api/admin/audit`, `GET /api/admin/logs` |

## Behaviour worth knowing

- **QR fragment:** `/pair#code=…` is read once and removed from the address bar; the fragment is never sent to the server in a URL.
- **Revocation:** any 401 with `UNAUTHORIZED` / `DEVICE_REVOKED` clears the stored token and returns to pairing with the server's message.
- **Streaming:** events `accepted → queued* → started → token* → done | error`; the UI shows "Waiting in line (#n)…", "Loading the model…", the live text and a Stop button (cancel route + fetch abort).
- **Model text** is parsed into data and rendered by React, so model output can never inject HTML.
- **Large downloads** always go through a confirmation dialog that states the size and free disk space.
