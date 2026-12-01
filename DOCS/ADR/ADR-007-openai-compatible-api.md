# ADR-007: Optional OpenAI-compatible API

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

Many tools and libraries speak the OpenAI Chat Completions API. Exposing it turns the host into a private "OpenAI-style" server for any
script, notebook or app on the LAN — without weakening security.

## Decision

- `GET /v1/models` and `POST /v1/chat/completions` (stream and non-stream, `stream_options.include_usage`) are served by the same
  `InferencePipeline` as the native chat: the same **device-token authentication**, queue, per-device limits, cancellation on disconnect
  and usage metrics.
- Client configuration: `base_url = http://<host>:47800/v1`, `api_key = <device token from pairing>`.
- The server **always prepends its runtime context** (real date, time, time zone) and merges every client `system`/`developer` message
  into **one leading system message** (some chat templates reject a second system message — a lesson recorded in the reference project).
- Model: the host's active model; `"local"` and `"default"` are accepted aliases; any other name → `404 model_not_found`.
- Limits: ≤ 200 messages, ≤ 200 000 characters, estimated prompt + reply must fit the context window → `400 context_length_exceeded`;
  the last message must be the user's.
- Unsupported (400): tools/function calling, non-text content, roles other than system/developer/user/assistant.
- The host can switch the whole `/v1` surface off in Settings (→ 404).

## Alternatives rejected

- *Exposing llama-server's own OpenAI endpoint on the LAN* — no per-device auth, no revocation, no queue fairness, no date context.
- *Unauthenticated `/v1` "for convenience"* — anyone on the Wi-Fi could use the host's GPU.

## Consequences

```python
from openai import OpenAI
client = OpenAI(base_url="http://192.168.1.20:47800/v1", api_key="lai_…device token…")
print(client.chat.completions.create(model="local", messages=[{"role": "user", "content": "Hello"}]).choices[0].message.content)
```
