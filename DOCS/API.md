# API reference

- Base URL: `http://<host>:47800` (LAN) — the host itself can use `http://127.0.0.1:47800`.
- Interactive documentation: **`/swagger`**; OpenAPI document: **`/openapi/v1.json`** (a copy is in [openapi.json](openapi.json)).
- Errors: always `{"error": {"code": "UPPER_SNAKE", "message": "friendly sentence"}}` (OpenAI routes use the OpenAI error shape).
- JSON is camelCase; enums are camelCase strings; times are ISO-8601 UTC.

## Authentication

| Group | Credential | Who |
|---|---|---|
| Public | none | anyone (health, info, pairing steps) |
| Device | `Authorization: Bearer lai_…` (from pairing) | paired devices, scripts, OpenAI SDKs |
| Host (admin) | loopback connection + loopback `Host` + `X-Admin-Key: adm_…` | the dashboard / Hub on the host only |

## Public

| Method | Path | Description |
|---|---|---|
| GET | `/api/health` | `{server, runtime, model, database}` — minimal, no details |
| GET | `/api/info` | `{name, version, product, pairingRequired, openAiCompatible}` |
| POST | `/api/pair` | `{code, deviceName, platform}` → `202 {requestId, pollSecret, status, expiresAt}` (10/min per address) |
| POST | `/api/pair/confirm` | `{requestId, pollSecret}` → `202 {status:"pending"}` or `200 {status:"paired", deviceId, token, deviceName, serverName}` |

## Device (Bearer token)

| Method | Path | Description |
|---|---|---|
| GET | `/api/me` | the calling device |
| GET | `/api/server` | server name, version, active model, runtime state, `ready`, queue, `maxMessageChars` |
| GET | `/api/models` | installed models (`active`, `loaded`) |
| GET | `/api/conversations` | this device's conversations (newest first) |
| POST | `/api/conversations` | `{title?}` → new empty conversation |
| GET | `/api/conversations/{id}` | `{conversation, messages[]}` (404 if not this device's) |
| POST | `/api/conversations/{id}/clear` | delete the messages, keep the conversation |
| DELETE | `/api/conversations/{id}` | delete |
| POST | `/api/chat` | `{conversationId?, message, maxTokens?, temperature?}` → `{requestId, conversationId, modelId, reply, finishReason, usage}` |
| POST | `/api/chat/stream` | same body → `text/event-stream` (below) |
| POST | `/api/chat/{requestId}/cancel` | stop this device's generation → `{cancelled:true}` or 404 |

### Stream events (`/api/chat/stream`)

```
event: accepted   data: {"requestId":"req_…","conversationId":"conv_…","modelId":"fast"}
event: queued     data: {"position":1}                      (only when waiting; repeated when it changes)
event: started    data: {"loadingModel":false,"modelId":"fast"}
event: token      data: {"text":"Hello"}                    (many)
event: done       data: {"finishReason":"stop","usage":{"promptTokens":120,"completionTokens":74,"queuedMs":0,"loadMs":null,
                         "firstTokenMs":52,"totalMs":600,"tokensPerSecond":137.7}}
event: error      data: {"code":"CANCELLED","message":"The answer was stopped."}
```

Validation failures (empty/too long message, unknown conversation, no model, AI stopped) are returned as a normal JSON error **before** the
stream starts.

## OpenAI-compatible (Bearer token)

| Method | Path | Description |
|---|---|---|
| GET | `/v1/models` | `{object:"list", data:[{id, object:"model", owned_by}]}` |
| POST | `/v1/chat/completions` | `messages`, `model?` (`local`/`default`/active id), `stream?`, `stream_options.include_usage?`, `max_tokens`/`max_completion_tokens?`, `temperature?` (0–2), `top_p?`, `stop?` |

```python
from openai import OpenAI
client = OpenAI(base_url="http://192.168.68.115:47800/v1", api_key="lai_…")
for chunk in client.chat.completions.create(model="local", stream=True,
                                            messages=[{"role": "user", "content": "Explain mDNS in one paragraph."}]):
    print(chunk.choices[0].delta.content or "", end="")
```

Details and limits: [ADR-007](ADR/ADR-007-openai-compatible-api.md).

## Host / admin (`/api/admin`, loopback + key)

| Method | Path | Description |
|---|---|---|
| GET | `/session` | key check → `{ok, serverName}` |
| GET | `/overview` | status, uptime, active model, runtime, queue, devices, requests, today's usage, CPU/RAM/GPU, hardware, URLs, engine job |
| GET | `/health` | `{server, runtime, model, database, network, loadedModel, runtimeError, healthy}` |
| GET | `/hardware` | `{profile, recommendation}` |
| GET | `/models` | models + state + jobs + recommendation + free disk + models folder |
| POST | `/models/{id}/install` | `{confirm:true}` → 202 job (409 without confirm, 507 not enough disk) |
| POST | `/models/{id}/cancel` · `/verify` · `/repair` | cancel download · re-hash `{ok}` · re-download (`{confirm:true}`) |
| DELETE | `/models/{id}` | remove |
| POST | `/models/{id}/select` | `{start?:true}` make active (and load) |
| GET | `/runtime` | `{status, desiredRunning, engineJob}` |
| POST | `/runtime/start` · `/runtime/stop` | load / unload the active model |
| GET | `/devices` | all devices (never token hashes) |
| PATCH | `/devices/{id}` | `{displayName}` rename |
| DELETE | `/devices/{id}` | revoke |
| POST | `/pairing` | current QR session (`?forceNew=true` for a new one) |
| GET | `/pairing/{sessionId}` | `{open}` |
| GET | `/pairing-requests` | pending requests |
| POST | `/pairing-requests/{id}/approve` · `/deny` | decide |
| GET | `/usage?hours=24` | `{since, summary, recent[]}` — totals, errors, cancelled, tokens, avg first token / total / tokens/s / queued, p95, by model, by device, hourly |
| GET | `/audit?limit=100` | audit events (newest first) |
| GET | `/logs?lines=200` | last log lines (redacted) |
| GET / PUT | `/settings` | settings (validated; 400 with the reason) + read-only port, data folder, LAN mode |
| POST | `/chat/stream` | the host's test chat (same events) |
| GET / DELETE | `/chat/conversations[/{id}]` | host test chat history |
| POST | `/chat/{requestId}/cancel` | stop a host chat generation |

## Status codes

| HTTP | Codes |
|---|---|
| 400 | `VALIDATION_FAILED`, `PAIRING_CODE_INVALID`, `SETTINGS_INVALID`, `DEVICE_NAME_REQUIRED`, `context_length_exceeded` |
| 401 | `UNAUTHORIZED`, `DEVICE_REVOKED` |
| 403 | `ADMIN_ONLY`, `PAIRING_DENIED` |
| 404 | `NOT_FOUND`, `model_not_found` |
| 409 | `CONFIRMATION_REQUIRED` |
| 410 | `PAIRING_EXPIRED` |
| 413 | `REQUEST_TOO_LARGE` |
| 422 | `CHECKSUM_MISMATCH` |
| 429 | `QUEUE_FULL`, `DEVICE_QUEUE_FULL`, `TOO_MANY_ATTEMPTS` |
| 502 | `DOWNLOAD_FAILED`, `INFERENCE_FAILED` |
| 503 | `NO_MODEL`, `MODEL_NOT_LOADED`, `MODEL_NOT_INSTALLED`, `MODEL_CORRUPT`, `LOW_MEMORY`, `ENGINE_CRASHED`, `ENGINE_START_FAILED`, `ENGINE_DOWNLOAD_FAILED` |
| 507 | `NOT_ENOUGH_DISK` |
