namespace Toolsemble.Content;

/// <summary>
/// Source-scoped media authoring and request-scoped media reading.
/// Explicit source operations are for authorized editors; request reads must apply
/// the active mode's visibility rules, including shadowing between sources.
/// </summary>
public interface IContentAssetService
{
    Task<IReadOnlyList<ContentAssetInfo>> GetForSourceAsync(
        string sourceKey,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ContentAssetInfo>> SearchSourceAsync(
        string sourceKey, string query, int limit = 24,
        CancellationToken cancellationToken = default);
    Task<ContentAssetInfo?> GetInfoFromSourceAsync(
        string sourceKey, string assetKey, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ContentAssetInfo>> GetForPageAsync(
        string sourceKey,
        string slug,
        CancellationToken cancellationToken = default);

    /// <summary>Validates and stores uploaded media in the selected writable source.</summary>
    Task<ContentAssetInfo> UploadAsync(
        string sourceKey,
        string fileName,
        string mediaType,
        Stream stream,
        long declaredLength,
        CancellationToken cancellationToken = default);

    Task<IReadOnlySet<string>> GetDependencyKeysAsync(string sourceKey, string slug, CancellationToken cancellationToken = default);
    Task AttachAsync(string sourceKey, string slug, string assetSourceKey, string assetKey, CancellationToken cancellationToken = default);
    Task DetachAsync(string sourceKey, string slug, string assetKey, CancellationToken cancellationToken = default);

    /// <summary>Resolves only media visible through the current request's authorized content scope.</summary>
    Task<ContentAssetFile?> GetForRequestAsync(
        string assetKey,
        string fileName,
        CancellationToken cancellationToken = default);

    Task<ContentAssetFile?> GetFromSourceAsync(
        string sourceKey,
        string assetKey,
        CancellationToken cancellationToken = default);
}
