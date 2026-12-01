# Clean Architecture in this project

The backend follows Clean Architecture (decision: [ADR-002](ADR/ADR-002-clean-architecture.md)). The rule: **source dependencies point
inward**. Inner layers define *what* they need as interfaces (ports); outer layers provide *how*.

```
┌──────────────────────────────────────────────────────────────────────┐
│ Api (LocalAiServer.Api)          HTTP endpoints, auth filters, SSE   │
│  ┌────────────────────────────────────────────────────────────────┐  │
│  │ Infrastructure                SQLite, llama.cpp, mDNS, files…  │  │
│  │  ┌──────────────────────────────────────────────────────────┐  │  │
│  │  │ Application        use cases, queue, pipeline, PORTS     │  │  │
│  │  │  ┌────────────────────────────────────────────────────┐  │  │  │
│  │  │  │ Domain     entities and rules (no dependencies)    │  │  │  │
│  │  │  └────────────────────────────────────────────────────┘  │  │  │
│  │  └──────────────────────────────────────────────────────────┘  │  │
│  └────────────────────────────────────────────────────────────────┘  │
└──────────────────────────────────────────────────────────────────────┘
```

## Layers

| Layer | Project | Contains | May reference |
|---|---|---|---|
| Domain | `BACKEND/src/Domain` | `Device`, `PairingSession`, `PairingRequest`, `Conversation`, `ChatMessage`, `ContextWindow`, `ModelDefinition`, `EngineDefinition`, `HardwareProfile`, `GpuInfo`, `ModelRecommender`, `AuditEventTypes`, `UsageRecord`, `DomainException` | nothing |
| Application | `BACKEND/src/Application` | **Ports** (`Abstractions/Ports.cs`, `Abstractions/Runtime.cs`) and use cases (`Services/*`): pairing, devices, chat, models, runtime coordination, inference pipeline, queue, settings, status; `FriendlyErrors` | Domain, `Microsoft.Extensions.Logging.Abstractions` |
| Infrastructure | `BACKEND/src/Infrastructure` | Port implementations: `Persistence/*` (SQLite), `Runtime/*` (llama.cpp process, engine installer, job object), `Models/*` (verified downloads, model files), `Network/*` (mDNS, LAN addresses), `Hardware/*`, `Security/*` (tokens, clock, admin key, QR), `Catalog/*`, `Logging/*`, `DependencyInjection.cs` | Application, Domain, SQLite, QRCoder |
| Api | `BACKEND/src/Api` | `LocalAiServerApp` (composition root), `Endpoints/*`, `Http/*` (auth filters, errors, SSE, rate limits, security headers), `Hosting/ServerLifecycle` | everything above |
| Host app | `LOCAL-HUB/src/Hub` | WinForms window + tray; calls `LocalAiServerApp.Build` | Api |

## Ports and their implementations

| Port (Application) | Implementation (Infrastructure) | Test double |
|---|---|---|
| `ILocalInferenceRuntime` | `LlamaCppRuntime` | `ScriptedRuntime` (integration tests) |
| `IModelCatalog` | `JsonModelCatalog` (`catalog/models.json`) | JSON string catalog |
| `IModelStore` | `FileModelStore` + `VerifiedDownloader` | real class + fake HTTP handler |
| `IDeviceRegistry` | `SqliteDeviceRegistry` | `MemoryDevices` |
| `IConversationRepository`, `IAuditLog`, `IUsageRepository`, `ISettingsStore`, `IDatabaseHealth` | `Sqlite*` | `MemoryAudit`, `MemorySettings` |
| `INetworkDiscovery` | `MdnsDiscovery` | `NoDiscovery` |
| `INetworkInfo` | `NetworkInfo` | fixed list |
| `IHardwareInfoProvider`, `ISystemMetrics` | `HardwareInfoProvider`, `SystemMetrics` | synthetic `HardwareProfile` |
| `IClock` | `SystemClock` (reads the time zone every call) | `FakeClock` |
| `ITokenService` | `TokenService` | real class |
| `IQrCodeRenderer` | `QrCodeRenderer` (QRCoder) | real class |

## How the rule is enforced

- **Project references**: Domain has none; Application references only Domain; nothing references Api except the Hub and the integration
  tests. A forbidden dependency does not compile.
- **Registrations use `TryAdd`** (`DependencyInjection.AddLocalAiServer`): tests register replacements first (e.g. the scripted runtime),
  without touching production code.
- **Errors cross layers as codes**: Domain throws `DomainException(code)`, Application `AppException(code)` / `RuntimeException(code)`;
  only the Api maps codes to HTTP statuses (`Http/Errors.cs`).

## Example: adding another runtime

1. Implement `ILocalInferenceRuntime` in `Infrastructure/Runtime/OnnxRuntime.cs`.
2. Register it in `DependencyInjection` (or behind a setting).
3. Nothing in Application, Domain, Api, the dashboard or the clients changes.
