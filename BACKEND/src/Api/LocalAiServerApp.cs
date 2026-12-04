using System.Text.Json.Serialization;
using LocalAiServer.Api.Endpoints;
using LocalAiServer.Api.Hosting;
using LocalAiServer.Api.Http;
using LocalAiServer.Application;
using LocalAiServer.Infrastructure;
using LocalAiServer.Infrastructure.Logging;
using LocalAiServer.Infrastructure.Security;

namespace LocalAiServer.Api;

/// <summary>
/// Composition root. Used three ways: the console server (<c>dotnet run</c>), the Local Hub desktop app (in-process), and integration
/// tests (with a test server and a scripted runtime).
/// </summary>
public static class LocalAiServerApp
{
    public static ServerOptions ReadOptions(IConfiguration config)
    {
        var section = config.GetSection("LocalAiServer");
        var o = new ServerOptions
        {
            Port = section.GetValue("Port", 47800),
            ListenOnLan = section.GetValue("ListenOnLan", true),
            DiscoveryHostName = section.GetValue("DiscoveryHostName", "local-ai") ?? "local-ai",
            CloudUrl = section.GetValue("CloudUrl", ServerOptions.DefaultCloudUrl),
            DataDirectory = section.GetValue<string>("DataDirectory") is { Length: > 0 } d ? d : ServerOptions.DefaultDataDirectory,
            Version = typeof(LocalAiServerApp).Assembly.GetName().Version?.ToString(3) ?? "1.0.0",
        };
        // environment overrides (scripts, tests): LAI_DATA_DIR, LAI_PORT, LAI_LOOPBACK_ONLY=1
        if (Environment.GetEnvironmentVariable("LAI_DATA_DIR") is { Length: > 0 } dir) o = o with { DataDirectory = dir };
        if (int.TryParse(Environment.GetEnvironmentVariable("LAI_PORT"), out var port)) o = o with { Port = port };
        if (Environment.GetEnvironmentVariable("LAI_LOOPBACK_ONLY") == "1") o = o with { ListenOnLan = false };
        // LAI_CLOUD_URL=off (or empty) disables the cloud; any other value replaces the default cloud
        if (Environment.GetEnvironmentVariable("LAI_CLOUD_URL") is { } cloud)
            o = o with { CloudUrl = cloud is "" or "off" ? null : cloud.TrimEnd('/') };
        if (o.CloudUrl is { Length: 0 }) o = o with { CloudUrl = null };
        return o;
    }

    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null, ServerOptions? options = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot"),
        });
        options ??= ReadOptions(builder.Configuration);
        Directory.CreateDirectory(options.DataDirectory);

        var fileLogs = new JsonFileLoggerProvider(new DataPaths(options.DataDirectory).Logs);
        builder.Logging.AddProvider(fileLogs);
        builder.Services.AddSingleton(fileLogs);
        builder.WebHost.ConfigureKestrel(k =>
        {
            if (options.ListenOnLan) k.ListenAnyIP(options.Port);
            else k.ListenLocalhost(options.Port);
            k.Limits.MaxRequestBodySize = 1_000_000;
            k.Limits.MaxRequestHeadersTotalSize = 32 * 1024;
            k.AddServerHeader = false;
        });
        builder.Services.ConfigureHttpJsonOptions(j =>
        {
            j.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase));
            j.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        });
        builder.Services.AddLocalAiRateLimits();
        builder.Services.AddOpenApi(o => o.AddDocumentTransformer((doc, _, _) =>
        {
            doc.Info.Title = "Local AI Server API";
            doc.Info.Description = "Private AI server for devices on the local network. Device routes need 'Authorization: Bearer <device token>' "
                                   + "obtained by pairing; /api/admin routes are host-only (loopback + X-Admin-Key).";
            return Task.CompletedTask;
        }));
        builder.Services.AddSingleton<DeviceAuthFilter>();
        builder.Services.AddSingleton<AdminAuthFilter>();
        configure?.Invoke(builder);
        builder.Services.AddLocalAiServer(options, Path.Combine(AppContext.BaseDirectory, "catalog", "models.json"));
        builder.Services.AddHostedService<ServerLifecycle>();

        var app = builder.Build();
        app.UseFriendlyErrors();
        app.UseMiddleware<RelayGateMiddleware>();
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseRateLimiter();
        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapOpenApi("/openapi/{documentName}.json");
        app.UseSwaggerUI(o =>
        {
            o.SwaggerEndpoint("/openapi/v1.json", "Local AI Server API");
            o.RoutePrefix = "swagger";
            o.DocumentTitle = "Local AI Server API";
        });

        app.MapPublicEndpoints();
        app.MapDeviceEndpoints();
        app.MapOpenAiEndpoints();
        app.MapAdminEndpoints();

        // the host dashboard and the device client are two pages of the same static build
        app.MapGet("/admin", (IWebHostEnvironment env) => Page(env, "admin.html")).ExcludeFromDescription();
        app.MapGet("/admin/{*rest}", (IWebHostEnvironment env) => Page(env, "admin.html")).ExcludeFromDescription();
        app.MapFallback((HttpContext http, IWebHostEnvironment env) =>
            http.Request.Path.StartsWithSegments("/api") || http.Request.Path.StartsWithSegments("/v1")
                ? Errors.From(FriendlyErrors.NotFound, FriendlyErrors.For(FriendlyErrors.NotFound))
                : Page(env, "index.html")).ExcludeFromDescription();
        return app;
    }

    private static IResult Page(IWebHostEnvironment env, string name)
    {
        var file = Path.Combine(env.WebRootPath ?? "", name);
        return File.Exists(file)
            ? Results.File(file, "text/html; charset=utf-8")
            : Results.Text("<h1>Local AI Server</h1><p>The dashboard is not built. Run scripts/build.ps1.</p>", "text/html");
    }

    /// <summary>The online dashboard for this computer (cloud address + host id + key in the fragment, never sent to the cloud), or null.</summary>
    public static string? OnlineDashboardUrl(WebApplication app)
    {
        var remote = app.Services.GetRequiredService<LocalAiServer.Application.Abstractions.IRemoteAccess>();
        if (remote.PublicUrl is not { } url || remote.HostId is not { } host) return null;
        var key = app.Services.GetRequiredService<AdminKeyStore>().Key;
        return $"{url}/admin#host={host}&key={key}";
    }

    /// <summary>The address the host's own browser uses for the dashboard, with the admin key in the fragment (not sent over the network).</summary>
    public static string DashboardUrl(WebApplication app)
    {
        var o = app.Services.GetRequiredService<ServerOptions>();
        var key = app.Services.GetRequiredService<AdminKeyStore>().Key;
        return $"http://127.0.0.1:{o.Port}/admin#key={key}";
    }
}
