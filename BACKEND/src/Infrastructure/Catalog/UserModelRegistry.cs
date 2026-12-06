using System.Text.Json;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain;
using LocalAiServer.Domain.Catalog;

namespace LocalAiServer.Infrastructure.Catalog;

/// <summary>
/// The host's own models (<c>user-models.json</c> in the data folder): files pinned from Hugging Face and existing files on this computer.
/// Each entry is validated like a catalog entry; an entry that no longer validates is skipped instead of stopping the server.
/// </summary>
public sealed class JsonUserModelRegistry : IUserModelRegistry
{
    private readonly string _path;
    private readonly Lock _lock = new();
    private List<ModelDefinition> _models;

    public JsonUserModelRegistry(string path)
    {
        _path = path;
        _models = Load(path);
    }

    public IReadOnlyList<ModelDefinition> Models
    {
        get { lock (_lock) return _models.ToList(); }
    }

    public async Task AddAsync(ModelDefinition model, CancellationToken ct)
    {
        model.Validate();
        List<ModelDefinition> next;
        lock (_lock)
        {
            next = _models.Where(m => !string.Equals(m.Id, model.Id, StringComparison.OrdinalIgnoreCase)).Append(model).ToList();
            _models = next;
        }
        await SaveAsync(next, ct);
    }

    public async Task<bool> RemoveAsync(string id, CancellationToken ct)
    {
        List<ModelDefinition> next;
        lock (_lock)
        {
            next = _models.Where(m => !string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)).ToList();
            if (next.Count == _models.Count) return false;
            _models = next;
        }
        await SaveAsync(next, ct);
        return true;
    }

    private async Task SaveAsync(List<ModelDefinition> models, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(new { models = models.Select(JsonModelCatalog.ModelEntry.From) }, JsonModelCatalog.Options);
        var tmp = _path + ".tmp";
        await File.WriteAllTextAsync(tmp, json, ct);
        File.Move(tmp, _path, overwrite: true);
    }

    private static List<ModelDefinition> Load(string path)
    {
        if (!File.Exists(path)) return new();
        try
        {
            var doc = JsonSerializer.Deserialize<UserFile>(File.ReadAllText(path), JsonModelCatalog.Options);
            var list = new List<ModelDefinition>();
            foreach (var e in doc?.Models ?? new())
            {
                try
                {
                    var m = e.ToDefinition();
                    m.Validate();
                    list.Add(m);
                }
                catch (DomainException) { }
            }
            return list;
        }
        catch (Exception e) when (e is JsonException or IOException) { return new(); }
    }

    private sealed class UserFile
    {
        public List<JsonModelCatalog.ModelEntry>? Models { get; set; }
    }
}

/// <summary>The reviewed catalog followed by the host's own models. Ids are unique: a user model never shadows a catalog one.</summary>
public sealed class CompositeModelCatalog(JsonModelCatalog builtIn, IUserModelRegistry user) : IModelCatalog
{
    public IReadOnlyList<ModelDefinition> Models =>
        builtIn.Models.Concat(user.Models.Where(u => builtIn.Find(u.Id) is null)).ToList();

    public EngineDefinition? EngineFor(string platform) => builtIn.EngineFor(platform);

    public ModelDefinition? Find(string id) =>
        builtIn.Find(id) ?? user.Models.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    public string? UpdatedAt => builtIn.UpdatedAt;
}
