using System.Diagnostics;
using Microsoft.Win32;

namespace LocalAiServer.Hub;

/// <summary>
/// The downloaded LocalAIServer.exe is its own installer: started from Downloads (or anywhere else) it offers to install itself for the
/// current user — no administrator rights, no PowerShell, no unzipping. <c>--uninstall</c> (Settings → Apps) removes it again.
/// <list type="bullet">
/// <item>Program files: %LOCALAPPDATA%\Programs\LocalAIServer (replaced on every install, so installing a newer download updates it).</item>
/// <item>Data (models, devices, settings): %LOCALAPPDATA%\LocalAIServer, kept on update and, unless the user asks, on uninstall.</item>
/// </list>
/// </summary>
internal static class SelfInstall
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LocalAIServer";
    private const string ShortcutName = "Miles.lnk";
    private const string OldShortcutName = "Local AI Server.lnk"; // before the Miles name

    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "LocalAIServer");
    private static string InstalledExe => Path.Combine(InstallDir, "LocalAIServer.exe");
    private static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalAIServer");

    private static string CurrentDir => Path.GetDirectoryName(Environment.ProcessPath!)!;

    public static bool IsInstalledCopy => string.Equals(Path.GetFullPath(CurrentDir).TrimEnd('\\'), Path.GetFullPath(InstallDir).TrimEnd('\\'),
        StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Called at start-up. Returns true when this process should exit (the user installed or cancelled); after an install the caller
    /// releases the single-instance lock and then calls <see cref="StartInstalled"/>, so the installed copy is never turned away by it.
    /// Development runs (dotnet run, a bin folder) and <c>--portable</c> skip the offer.
    /// </summary>
    public static bool OfferInstall(string[] args)
    {
        if (IsInstalledCopy || args.Contains("--portable") || args.Contains("--minimized")) return false;
        if (CurrentDir.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase) || File.Exists(Path.Combine(CurrentDir, "LocalAIServer.pdb"))) return false;

        var update = File.Exists(InstalledExe);
        var answer = MessageBox.Show(
            update ? T.Get("install.update") : T.Get("install.ask"),
            T.Get("app.name"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1,
            T.Rtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0);
        if (answer == DialogResult.Cancel) return true;
        if (answer == DialogResult.No) return false; // run from here without installing

        try
        {
            StopOtherCopies();
            Directory.CreateDirectory(InstallDir);
            CopyDirectory(CurrentDir, InstallDir);
            CreateShortcuts();
            Register();
            Installed = true;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(T.Get("install.failed") + "\n\n" + e.Message, T.Get("app.name"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    /// <summary>True after <see cref="OfferInstall"/> installed this copy.</summary>
    public static bool Installed { get; private set; }

    public static void StartInstalled() =>
        Process.Start(new ProcessStartInfo(InstalledExe) { UseShellExecute = true, WorkingDirectory = InstallDir });

    /// <summary>Settings → Apps → Uninstall. Keeps the downloaded models unless the user chooses to delete them.</summary>
    public static int Uninstall()
    {
        var sure = MessageBox.Show(T.Get("uninstall.ask"), T.Get("app.name"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (sure != DialogResult.Yes) return 0;
        var removeData = MessageBox.Show(T.Get("uninstall.data"), T.Get("app.name"), MessageBoxButtons.YesNo, MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        StopOtherCopies();
        // our own engine only (never another llama.cpp or Ollama the user runs)
        foreach (var p in Process.GetProcessesByName("llama-server"))
        {
            try { if (p.MainModule?.FileName?.StartsWith(DataDir, StringComparison.OrdinalIgnoreCase) == true) p.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        try
        {
            using (var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true)) run?.DeleteValue("LocalAIServer", false);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { }
        foreach (var lnk in ShortcutPaths().Concat(ShortcutPaths(OldShortcutName))) TryDelete(lnk);

        // this exe lives in the folder being removed: delete it a moment after exiting
        var targets = $"rmdir /s /q \"{InstallDir}\"" + (removeData ? $" & rmdir /s /q \"{DataDir}\"" : "");
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 3 127.0.0.1 >nul & {targets}") { CreateNoWindow = true, UseShellExecute = false });
        MessageBox.Show(removeData ? T.Get("uninstall.doneAll") : T.Get("uninstall.doneKept").Replace("{dir}", DataDir), T.Get("app.name"));
        return 0;
    }

    /// <summary>Stops the installed copy (its files are about to be replaced or removed). Copies running from other folders are left alone.</summary>
    private static void StopOtherCopies()
    {
        var me = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName("LocalAIServer"))
        {
            if (p.Id == me) continue;
            try
            {
                if (!string.Equals(p.MainModule?.FileName, InstalledExe, StringComparison.OrdinalIgnoreCase)) continue;
                p.Kill(entireProcessTree: true);
                p.WaitForExit(5000);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    private static void CopyDirectory(string from, string to)
    {
        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file);
            // the single-file download may have been saved as "LocalAIServer (1).exe" or "LocalAIServer-Setup.exe"
            var rel = Path.GetRelativePath(from, file);
            if (string.Equals(file, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) rel = "LocalAIServer.exe";
            else if (Path.GetDirectoryName(rel) is "" && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name != "LocalAIServer.exe") continue;
            else if (Path.GetDirectoryName(rel) is "" && !IsPackageFile(name)) continue; // other things in Downloads are not ours
            File.Copy(file, Path.Combine(to, rel), overwrite: true);
        }
    }

    /// <summary>When started from a folder like Downloads, only the app itself (and, for the zip package, its files) is copied.</summary>
    private static bool IsPackageFile(string name) => File.Exists(Path.Combine(CurrentDir, "LocalAIServer.deps.json"))
        && (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> ShortcutPaths(string name = ShortcutName) =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), name),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name),
    ];

    private static void CreateShortcuts()
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type is null) return;
        foreach (var old in ShortcutPaths(OldShortcutName)) TryDelete(old);
        dynamic shell = Activator.CreateInstance(type)!;
        foreach (var path in ShortcutPaths())
        {
            dynamic s = shell.CreateShortcut(path);
            s.TargetPath = InstalledExe;
            s.WorkingDirectory = InstallDir;
            s.Description = "Miles — your private AI";
            s.Save();
        }
    }

    private static void Register()
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Miles");
        key.SetValue("DisplayVersion", typeof(SelfInstall).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");
        key.SetValue("Publisher", "Miles (university project)");
        key.SetValue("DisplayIcon", InstalledExe);
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
