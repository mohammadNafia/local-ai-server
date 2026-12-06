using LocalAiServer.Domain.Catalog;

namespace LocalAiServer.Domain.Hardware;

/// <summary>One recommended model for a use case, with what a client needs to explain it (no prose: clients localize).</summary>
public sealed record UseCaseChoice(string ModelId, Suitability Suitability, bool RunsOnGpu, long SizeBytes, long NeededBytes, long AvailableBytes, string Basis);

/// <summary>
/// For one use case: the best fitting model already installed on this computer, and the best fitting model the host could download.
/// <see cref="DownloadIsUpgrade"/> is true when the download would be a better fit than the installed choice (for "fast": quicker; for
/// the others: larger, so usually more capable). When the installed choice is already the best fit, <see cref="Download"/> is null.
/// </summary>
public sealed record UseCaseRecommendation(string UseCase, UseCaseChoice? Installed, UseCaseChoice? Download, bool DownloadIsUpgrade);

/// <summary>
/// Pure rules on top of <see cref="ModelRecommender"/> fits:
/// <list type="number">
/// <item>Candidates are the models that serve the use case and are not TooLarge.</item>
/// <item>For chat and coding, Good beats Possible, then the larger model wins (more parameters / higher quality at the same quantization).</item>
/// <item>For fast, Good beats Possible, then the smaller model wins (quicker answers, less memory).</item>
/// <item>The download choice only considers models that are not installed; it is offered when it ranks above the installed choice, or when
/// nothing suitable is installed.</item>
/// </list>
/// </summary>
public static class UseCaseRecommender
{
    public static IReadOnlyList<UseCaseRecommendation> Recommend(IReadOnlyList<ModelDefinition> models, IReadOnlyList<ModelFit> fits,
        IReadOnlySet<string> installedIds, IReadOnlySet<string> downloadableIds)
    {
        var byId = models.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        var result = new List<UseCaseRecommendation>();
        foreach (var use in ModelUses.Recommended)
        {
            var ranked = fits
                .Where(f => f.Suitability != Suitability.TooLarge && byId.TryGetValue(f.ModelId, out var m) && m.Serves(use))
                .OrderBy(f => f.Suitability == Suitability.Good ? 0 : 1)
                .ThenBy(f => use == ModelUses.Fast ? byId[f.ModelId].SizeBytes : -byId[f.ModelId].SizeBytes)
                .ToList();
            var installed = ranked.FirstOrDefault(f => installedIds.Contains(f.ModelId));
            var download = ranked.FirstOrDefault(f => !installedIds.Contains(f.ModelId) && downloadableIds.Contains(f.ModelId));
            var upgrade = download is not null && (installed is null || ranked.IndexOf(download) < ranked.IndexOf(installed));
            result.Add(new UseCaseRecommendation(use, Choice(installed), upgrade ? Choice(download) : null, upgrade && installed is not null));
        }
        return result;

        UseCaseChoice? Choice(ModelFit? f) => f is null
            ? null
            : new UseCaseChoice(f.ModelId, f.Suitability, f.RunsOnGpu, byId[f.ModelId].SizeBytes, f.NeededBytes, f.AvailableBytes, f.Basis);
    }
}
