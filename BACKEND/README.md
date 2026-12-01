# BACKEND — Local AI Server

ASP.NET Core (.NET 10) server in Clean Architecture ([DOCS/CLEAN_ARCHITECTURE.md](../DOCS/CLEAN_ARCHITECTURE.md)).

```
BACKEND/
├── catalog/models.json          single source of truth: engine build + models (URL, size, SHA-256, RAM, context)
├── src/
│   ├── Domain/                  entities and rules — no dependencies
│   │   ├── Devices/ Pairing/ Chat/ Catalog/ Hardware/ Audit/ Usage/
│   ├── Application/             use cases + ports
│   │   ├── Abstractions/        Ports.cs (IDeviceRegistry, IModelStore, INetworkDiscovery, IClock, …), Runtime.cs (ILocalInferenceRuntime)
│   │   └── Services/            Pairing, Device, Chat, Model, RuntimeCoordinator, InferencePipeline, InferenceQueue, Settings, ServerStatus
│   ├── Infrastructure/          implementations
│   │   ├── Runtime/             LlamaCppRuntime, EngineInstaller, KillOnCloseJob
│   │   ├── Models/              VerifiedDownloader, FileModelStore
│   │   ├── Persistence/         SqliteDatabase (migrations), repositories
│   │   ├── Network/             MdnsDiscovery, DnsMessage, NetworkInfo
│   │   ├── Hardware/            HardwareInfoProvider, SystemMetrics
│   │   ├── Security/            TokenService, SystemClock, AdminKeyStore, QrCodeRenderer
│   │   ├── Catalog/ Logging/    JsonModelCatalog, JsonFileLoggerProvider
│   │   └── DependencyInjection.cs
│   └── Api/                     composition root + HTTP
│       ├── LocalAiServerApp.cs  Build(): Kestrel, JSON, rate limits, OpenAPI, static files, endpoints
│       ├── Endpoints/           Public, Device, OpenAi, Admin
│       ├── Http/                DeviceAuthFilter, AdminAuthFilter, Errors, Sse, RateLimits, security headers
│       └── Hosting/             ServerLifecycle (migrate, auto-start, discovery, settings reactions)
└── tests/
    ├── UnitTests/               81 tests
    └── IntegrationTests/        33 tests (TestServer + SQLite + ScriptedRuntime)
```

Run: `dotnet run --project BACKEND/src/Api` (build the dashboard first so `/` and `/admin` have pages). Swagger: `/swagger`.
Test: `dotnet test LocalAiServer.slnx`. Responsibilities: device registration, pairing, authentication, server and model information,
request routing, chat/session APIs, streaming, OpenAI compatibility, audit, usage metrics, health, configuration, device revocation, model
and runtime lifecycle.
