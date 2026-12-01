# ADR-002: Clean Architecture

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

The project mixes very different concerns: security rules (pairing, tokens), business rules (queue fairness, context trimming, model
recommendation) and volatile technology (llama.cpp process flags, SQLite, UDP multicast, the Windows registry). A professor must be able to
see the boundaries, and tests must exercise the rules without a GPU or a network.

## Decision

Four .NET projects with one-way dependencies (arrows point at what a project depends on):

```
Api  ──►  Infrastructure  ──►  Application  ──►  Domain
(HTTP, SSE,         (SQLite, llama.cpp,       (use cases, ports,      (entities, rules,
 auth filters)       mDNS, hardware, QR)       queue, pipeline)        no dependencies)
```

- **Domain** — `Device`, `PairingSession`, `PairingRequest`, `Conversation`, `ContextWindow`, `ModelDefinition`, `HardwareProfile`,
  `ModelRecommender`. No package references at all.
- **Application** — use cases (`PairingService`, `DeviceService`, `ChatService`, `ModelService`, `RuntimeCoordinator`,
  `InferencePipeline`, `InferenceQueue`, `ServerStatusService`, `SettingsService`) and the **ports** (interfaces): `ILocalInferenceRuntime`,
  `IDeviceRegistry`, `IConversationRepository`, `IModelStore`, `IModelCatalog`, `INetworkDiscovery`, `INetworkInfo`,
  `IHardwareInfoProvider`, `ISystemMetrics`, `IClock`, `ITokenService`, `IAuditLog`, `IUsageRepository`, `ISettingsStore`,
  `IQrCodeRenderer`. Depends only on Domain (+ logging abstractions).
- **Infrastructure** — implementations of the ports: `LlamaCppRuntime`, `EngineInstaller`, `FileModelStore`, `VerifiedDownloader`,
  `Sqlite*` repositories, `MdnsDiscovery`, `NetworkInfo`, `HardwareInfoProvider`, `SystemMetrics`, `TokenService`, `QrCodeRenderer`,
  `JsonModelCatalog`, `JsonFileLoggerProvider`.
- **Api** — composition root (`LocalAiServerApp`) and HTTP endpoints only. The **Local Hub** desktop app hosts the same composition root
  in-process.

`IClock` is a port on purpose: every model request gets the host's real date (see LOCAL_AI.md), and tests can pin any date.

## Alternatives rejected

- *One project with folders* — boundaries would exist only by convention; nothing would stop SQL in an endpoint.
- *Hexagonal with one project per adapter* — more projects than the code size justifies.
- *The reference project's single-file companion* — fine for a prototype, not testable at the level a university project needs.

## Consequences

- 114 automated tests run without a GPU (a scripted runtime substitutes at the `ILocalInferenceRuntime` seam), while a separate E2E test
  exercises the real engine and model.
- Adding a runtime (ONNX, a remote GPU box) means one new class in Infrastructure and one DI registration.
