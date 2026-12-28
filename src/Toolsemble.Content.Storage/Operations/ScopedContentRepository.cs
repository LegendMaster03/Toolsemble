using Microsoft.EntityFrameworkCore;

namespace Toolsemble.Content.Storage;

/// <summary>
/// Builds the effective content catalog from the sources selected for the request.
/// Later sources can override earlier content identities and route slugs; this
/// composition is independent of which normal site mode owns the final page.
/// </summary>
public class ScopedContentRepository : IContentRepository
{
    private readonly IContentReadScopeAccessor _scopeAccessor;
    private readonly IContentSourceRegistry _sourceRegistry;

    public ScopedContentRepository(
        IContentReadScopeAccessor scopeAccessor,
        IContentSourceRegistry sourceRegistry)
    {
        _scopeAccessor = scopeAccessor;
        _sourceRegistry = sourceRegistry;
    }

    public async Task<IReadOnlyList<ContentItem>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var sources = _sourceRegistry.SelectForScope(_scopeAccessor.GetCurrent());

        var itemsById = new Dictionary<string, ContentItem>(StringComparer.OrdinalIgnoreCase);
        var slugOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var source in sources)
        {
            await using var dbContext = _sourceRegistry.CreateContext(source.Key);
            var sourceRepository = new DatabaseContentRepository(dbContext);
            var sourceItems = await sourceRepository.GetAllAsync(cancellationToken);

            foreach (var item in sourceItems)
            {
                item.SourceKey = source.Key;

                // Sources are ordered from base to override. Later sources replace matching stable IDs.
                if (itemsById.TryGetValue(item.Id, out var replacedItem))
                {
                    slugOwners.Remove(replacedItem.Slug);
                }

                // A later source may also intentionally move a route to a stable ID that previously belonged
                // to another page. The later source owns that slug in the composed catalog.
                if (slugOwners.TryGetValue(item.Slug, out var replacedId)
                    && !string.Equals(replacedId, item.Id, StringComparison.OrdinalIgnoreCase))
                {
                    itemsById.Remove(replacedId);
                }

                itemsById[item.Id] = item;
                slugOwners[item.Slug] = item.Id;
            }
        }

        return itemsById.Values.ToList();
    }

    public async Task<ContentItem?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        var items = await GetAllAsync(cancellationToken);
        return items.SingleOrDefault(item => string.Equals(item.Slug, slug, StringComparison.OrdinalIgnoreCase));
    }

}
