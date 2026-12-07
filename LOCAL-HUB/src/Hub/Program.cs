using Microsoft.AspNetCore.Builder;
using System.Diagnostics;
using LocalAiServer.Api;
using LocalAiServer.Application;
using LocalAiServer.Infrastructure;

namespace LocalAiServer.Hub;

/// <summary>
/// The Miles desktop app (LocalAIServer.exe), the application the owner starts. It runs the whole server in-process — no terminal, no separate
/// service — and shows a small window with the server status, the pairing QR code and approval prompts, plus a tray icon.
/// <list type="bullet">
/// <item>One instance per Windows user (a second start just opens the dashboard of the running one).</item>
/// <item><c>--minimized</c> (used by "Start with Windows") starts in the tray.</item>
/// <item>Closing the window keeps the server running in the tray; "Quit" stops it (and the AI engine with it).</item>
/// </list>
/// </summary>
internal static class Program
{
    /// <summary>One instance per data folder: a test copy with its own LAI_DATA_DIR can run next to the installed app.</summary>
    private static string MutexName => Environment.GetEnvironmentVariable("LAI_DATA_DIR") is { Length: > 0 } dir
        ? @"Local\LocalAIServer.Hub." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(dir.ToLowerInvariant())))[..16]
        : @"Local\LocalAIServer.Hub";

    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Contains("--uninstall")) return SelfInstall.Uninstall();

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var first);
        if (!first)
        {
            OpenRunningDashboard();
            return 0;
        }
        // the downloaded exe installs itself (no PowerShell, no unzipping); the installed copy then starts on its own
        if (SelfInstall.OfferInstall(args))
        {
            mutex.ReleaseMutex();
            if (SelfInstall.Installed) SelfInstall.StartInstalled();
            return 0;
        }
        System.Windows.Forms.Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        WebApplication app;
        try
        {
            app = LocalAiServerApp.Build(args.Where(a => a is not ("--minimized" or "--portable")).ToArray());
        }
        catch (Exception e)
        {
            MessageBox.Show("Local AI Server could not start:\n\n" + e.Message, "Local AI Server", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        using var form = new HubForm(app, startMinimized: args.Contains("--minimized"));
        System.Windows.Forms.Application.Run(form);
        return 0;
    }

    /// <summary>A second start (e.g. double-clicking the shortcut while the hub runs in the tray) opens the dashboard of the running instance.</summary>
    private static void OpenRunningDashboard()
    {
        try
        {
            var paths = new DataPaths(Environment.GetEnvironmentVariable("LAI_DATA_DIR") is { Length: > 0 } d ? d : ServerOptions.DefaultDataDirectory);
            var key = File.ReadAllText(paths.AdminKey).Trim();
            var port = int.TryParse(Environment.GetEnvironmentVariable("LAI_PORT"), out var p) ? p : 47800;
            Process.Start(new ProcessStartInfo($"http://127.0.0.1:{port}/admin#key={key}") { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(T.Get("running"), T.Get("app.name"));
        }
    }
}
