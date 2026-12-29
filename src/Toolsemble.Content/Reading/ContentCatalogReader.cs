namespace Toolsemble.Content;

/// <summary>
/// Presents the already-composed content repository through the active normal site's
/// listing and detail visibility rules. Synthetic developer inspection is a separate
/// authority path, not a way to expose other modes on public hosts.
/// </summary>
public sealed class ContentCatalogReader
{
    private readonly IContentRepository _repository;

    public ContentCatalogReader(IContentRepository repository)
    {
        _repository = repository;
    }

    public async Task<IReadOnlyList<ContentItem>> GetByContextAsync(
        string contextTag,
        ContentReadScope scope,
        bool includeUnlisted = false,
        CancellationToken cancellationToken = default)
    {
        var items = await _repository.GetAllAsync(cancellationToken);
        return items
            .Where(item => item.HasTag(contextTag))
            .Where(item => includeUnlisted || item.IsListed)
            .Where(item => IsEligibleForListing(item, scope))
            .ToList();
    }

    public async Task<ContentItem?> GetForDetailAsync(
        string slug,
        ContentReadScope scope,
        CancellationToken cancellationToken = default)
    {
        var item = await _repository.GetBySlugAsync(slug, cancellationToken);
        if (item is null)
        {
            return null;
        }

        return CanInspectDetail(item, scope) ? item : null;
    }

    public async Task<ContentItem?> GetForDetailByIdAsync(
        string contentKey,
        ContentReadScope scope,
        CancellationToken cancellationToken = default)
    {
        var items = await _repository.GetAllAsync(cancellationToken);
        var item = items.SingleOrDefault(candidate =>
            string.Equals(candidate.Id, contentKey, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            return null;
        }

        return CanInspectDetail(item, scope) ? item : null;
    }

    private static bool IsEligibleForListing(ContentItem item, ContentReadScope scope)
    {
        // Cross-mode inspection is a developer capability of synthetic Development, not a
        // consequence of merely being on the trusted preview surface. Database/source composition
        // has already happened below this service, so developer inspection can not bypass the
        // selected source set.
        if (scope.CanInspectAcrossModes)
        {
            return true;
        }

        if (scope.ActiveModeId is { Length: > 0 } activeModeId)
        {
            return item.IsVisibleInMode(activeModeId);
        }

        // Framework fallback and a synthetic root without developer inspection authority expose
        // no normal-mode content.
        return false;
    }

    private static bool CanInspectDetail(ContentItem item, ContentReadScope scope) =>
        IsEligibleForListing(item, scope);

}
