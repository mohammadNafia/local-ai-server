using LocalAiServer.Api;

// Console host: `dotnet run --project BACKEND/src/Api`. Prints the dashboard address (with the host key) once the server listens.
var app = LocalAiServerApp.Build(args);
app.Lifetime.ApplicationStarted.Register(() =>
{
    Console.WriteLine();
    Console.WriteLine("  Local AI Server is running.");
    Console.WriteLine("  Dashboard (this computer only): " + LocalAiServerApp.DashboardUrl(app));
    Console.WriteLine("  API documentation:              http://127.0.0.1:" + app.Services.GetRequiredService<LocalAiServer.Application.ServerOptions>().Port + "/swagger");
    Console.WriteLine();
});
app.Run();

/// <summary>Entry point marker for tests.</summary>
public partial class Program;
