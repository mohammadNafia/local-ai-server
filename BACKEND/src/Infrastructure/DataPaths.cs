namespace LocalAiServer.Infrastructure;

/// <summary>
/// The one application-managed folder (default <c>%LOCALAPPDATA%\LocalAIServer</c>). Everything the server writes lives here, so an
/// uninstall removes it cleanly and nothing is scattered across the disk.
/// <code>
/// LocalAIServer\
///   data.db          SQLite: devices, settings, conversations, audit, usage, model metadata
///   admin.key        host dashboard key (readable only by this Windows user)
///   engine\&lt;id&gt;\     the pinned llama.cpp build
///   models\          GGUF files + .verified markers (never inside the database)
///   downloads\       partial engine downloads
///   logs\            structured JSON-lines logs
/// </code>
/// </summary>
public sealed class DataPaths(string root)
{
    public string Root { get; } = Path.GetFullPath(root);
    public string Database => Path.Combine(Root, "data.db");
    public string AdminKey => Path.Combine(Root, "admin.key");
    public string HostKey => Path.Combine(Root, "host.key");
    public string EngineRoot => Path.Combine(Root, "engine");
    public string Models => Path.Combine(Root, "models");
    public string Downloads => Path.Combine(Root, "downloads");
    public string Logs => Path.Combine(Root, "logs");

    public void EnsureCreated()
    {
        foreach (var d in new[] { Root, EngineRoot, Models, Downloads, Logs }) Directory.CreateDirectory(d);
    }
}
