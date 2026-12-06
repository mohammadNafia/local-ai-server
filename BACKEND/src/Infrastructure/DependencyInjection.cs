using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Application.Services;
using LocalAiServer.Infrastructure.Catalog;
using LocalAiServer.Infrastructure.Hardware;
using LocalAiServer.Infrastructure.Models;
using LocalAiServer.Infrastructure.Network;
using LocalAiServer.Infrastructure.Persistence;
using LocalAiServer.Infrastructure.Runtime;
using LocalAiServer.Infrastructure.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LocalAiServer.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Application services and their Infrastructure implementations. Every registration uses TryAdd, so tests (or a future
    /// runtime) can register a replacement first — e.g. a scripted <see cref="ILocalInferenceRuntime"/>.
    /// </summary>
    public static IServiceCollection AddLocalAiServer(this IServiceCollection services, ServerOptions options, string catalogPath)
    {
        var paths = new DataPaths(options.DataDirectory);
        paths.EnsureCreated();
        services.TryAddSingleton(options);
        services.TryAddSingleton(paths);
        services.TryAddSingleton(new SqliteDatabase(paths.Database));
        services.TryAddSingleton<IDatabaseHealth>(sp => sp.GetRequiredService<SqliteDatabase>());
        services.TryAddSingleton<IUserModelRegistry>(_ => new JsonUserModelRegistry(Path.Combine(paths.Root, "user-models.json")));
        services.TryAddSingleton<IModelCatalog>(sp => new CompositeModelCatalog(new JsonModelCatalog(catalogPath), sp.GetRequiredService<IUserModelRegistry>()));
        services.TryAddSingleton<IClock, SystemClock>();
        services.TryAddSingleton<ITokenService, TokenService>();
        services.TryAddSingleton<IQrCodeRenderer, QrCodeRenderer>();
        services.TryAddSingleton<AdminKeyStore>();
        services.TryAddSingleton<HostIdentity>();

        services.TryAddSingleton<IDeviceRegistry, SqliteDeviceRegistry>();
        services.TryAddSingleton<IConversationRepository, SqliteConversationRepository>();
        services.TryAddSingleton<IAuditLog, SqliteAuditLog>();
        services.TryAddSingleton<IUsageRepository, SqliteUsageRepository>();
        services.TryAddSingleton<ISettingsStore, SqliteSettingsStore>();

        services.TryAddSingleton(_ =>
        {
            var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.None }) { Timeout = Timeout.InfiniteTimeSpan };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LocalAIServer/" + options.Version);
            return new VerifiedDownloader(http);
        });
        services.TryAddSingleton<IModelStore, FileModelStore>();
        // short-timeout client for metadata: local runtime APIs and the Hugging Face API (never for model downloads)
        var meta = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        meta.DefaultRequestHeaders.UserAgent.ParseAdd("LocalAIServer/" + options.Version);
        services.TryAddSingleton<ILocalModelScanner>(_ => new LocalModelScanner(meta, paths));
        services.TryAddSingleton<IModelHub>(_ => new HuggingFaceHub(meta));
        services.TryAddSingleton<EngineInstaller>();
        services.TryAddSingleton<ILocalInferenceRuntime, LlamaCppRuntime>();
        services.TryAddSingleton<IHardwareInfoProvider, HardwareInfoProvider>();
        services.TryAddSingleton<ISystemMetrics, SystemMetrics>();
        services.TryAddSingleton<INetworkInfo, NetworkInfo>();
        services.TryAddSingleton<INetworkDiscovery, MdnsDiscovery>();
        services.TryAddSingleton<RelayForwardingKey>();
        services.TryAddSingleton<RelayConnector>();
        services.TryAddSingleton<IRemoteAccess>(sp => sp.GetRequiredService<RelayConnector>());

        services.TryAddSingleton<SettingsService>();
        services.TryAddSingleton<PairingService>();
        services.TryAddSingleton<DeviceService>();
        services.TryAddSingleton(_ => new InferenceQueue());
        services.TryAddSingleton<ActiveRequests>();
        services.TryAddSingleton<RuntimeCoordinator>();
        services.TryAddSingleton<InferencePipeline>();
        services.TryAddSingleton<ChatService>();
        services.TryAddSingleton<ModelService>();
        services.TryAddSingleton<ModelDiscoveryService>();
        services.TryAddSingleton<ServerStatusService>();
        return services;
    }
}
