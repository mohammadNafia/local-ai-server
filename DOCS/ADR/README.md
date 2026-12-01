# Architectural Decision Records

Each ADR records one decision: the context, what was decided, the alternatives that were rejected, and the consequences.

| ADR | Decision | Status |
|---|---|---|
| [ADR-001](ADR-001-embedded-local-inference-runtime.md) | Embedded llama.cpp server managed by the app, behind `ILocalInferenceRuntime` (no Ollama) | Accepted |
| [ADR-002](ADR-002-clean-architecture.md) | Clean Architecture: Domain ← Application ← Infrastructure ← Api | Accepted |
| [ADR-003](ADR-003-device-pairing-and-authentication.md) | QR / 6-digit pairing with host approval; one hashed bearer token per device | Accepted |
| [ADR-004](ADR-004-local-network-discovery.md) | mDNS / DNS-SD (`_localai._tcp.local`) with the QR link as fallback | Accepted |
| [ADR-005](ADR-005-streaming-protocol-and-queue.md) | Server-Sent Events over POST for streaming; a bounded fair queue in front of the model | Accepted |
| [ADR-006](ADR-006-model-management.md) | One JSON catalog, pinned SHA-256 downloads, explicit confirmation, verified marker | Accepted |
| [ADR-007](ADR-007-openai-compatible-api.md) | Optional, authenticated OpenAI-compatible `/v1` endpoints | Accepted |
| [ADR-008](ADR-008-sqlite-persistence.md) | SQLite (WAL) for devices, settings, conversations, audit, usage | Accepted |
| [ADR-009](ADR-009-host-admin-boundary-and-local-hub.md) | Host-only admin API (loopback + Host check + key) and a desktop Local Hub hosting the server in-process | Accepted |
