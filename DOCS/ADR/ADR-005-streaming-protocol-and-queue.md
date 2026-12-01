# ADR-005: Streaming protocol (SSE) and the request queue

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

Small local models generate 20–150 tokens per second; a 300-token answer takes seconds. Clients must see text as it is generated, be able
to stop it, and see when they are waiting behind others. A laptop can run only one or two generations at a time without freezing.

## Decision

**Server-Sent Events over a POST response** (`POST /api/chat/stream`, `text/event-stream`):

| event | data |
|---|---|
| `accepted` | `requestId`, `conversationId`, `modelId` (the id used to cancel) |
| `queued` | `position` (1-based; sent again when it changes) |
| `started` | `loadingModel`, `modelId` |
| `token` | `text` |
| `done` | `finishReason`, `usage` (promptTokens, completionTokens, queuedMs, loadMs, firstTokenMs, totalMs, tokensPerSecond) |
| `error` | `code`, `message` (friendly) |

Cancellation: closing the connection cancels the generation (the request-aborted token flows into the engine call), or
`POST /api/chat/{requestId}/cancel` (only the owning device). The partial answer is saved with status `partial`.

**Queue** (`InferenceQueue`): FIFO; at most `MaxConcurrentRequests` generations (default 1; the engine is started with the same number of
`--parallel` slots); a bounded line (`MaxQueuedRequests`, default 8 → `429 QUEUE_FULL`); at most `MaxQueuedPerDevice` (default 2) places per
device so one client cannot fill the line (`DEVICE_QUEUE_FULL`). Leaving at any point promotes the next waiter. Changing the concurrency
reloads the engine with the new slot count.

## Alternatives rejected

- *WebSocket* — bidirectional, but chat is request → stream of tokens. WebSockets need their own auth handshake, framing and reconnection
  logic; a separate cancel call covers the only client → server message needed.
- *Long polling* — latency and overhead per token.
- *gRPC streaming* — no native support in phone browsers.
- *Letting llama-server queue internally* — no per-device fairness, no position feedback, no limit on waiting requests.

## Consequences

- Browsers use `fetch()` + `ReadableStream` (EventSource cannot POST or send headers). The OpenAI endpoint uses the OpenAI chunk format
  (`data: {...}` … `data: [DONE]`) on the same pipeline.
- Measured: 109 token events spread over 0.82–0.86 s for a short answer; with two devices at once the second received `queued` position 1 and
  was answered right after the first.
