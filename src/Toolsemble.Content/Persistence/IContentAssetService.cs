namespace Toolsemble.Content;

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

    Task<ContentAssetFile?> GetForRequestAsync(
        string assetKey,
        string fileName,
        CancellationToken cancellationToken = default);

    Task<ContentAssetFile?> GetFromSourceAsync(
        string sourceKey,
        string assetKey,
        CancellationToken cancellationToken = default);
}
