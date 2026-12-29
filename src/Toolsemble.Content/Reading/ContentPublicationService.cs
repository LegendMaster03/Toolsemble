namespace Toolsemble.Content;

/// <summary>Represents exactly one outcome of a public detail lookup. A missing
/// detail and redirect indicates an unavailable route or invisible target.</summary>
public sealed record ContentPublicationResult(ContentItem? Item, string? ContextTag, string? RedirectSlug);

/// <summary>
/// Resolves content detail using the current trusted read scope. A redirect is
/// only a candidate until the current catalog proves that its target is visible
/// and has the requested route context. It never bypasses source composition.
/// </summary>
public sealed class ContentPublicationService(
    ContentCatalogReader catalog,
    IContentRedirectService redirects,
    IContentBodyRenderer renderer)
{
    public async Task<ContentPublicationResult> ResolveAsync(
        string slug, string routeNamespace, string requestedContext, ContentReadScope scope,
        string? fallbackContext = null, CancellationToken cancellationToken = default)
    {
        var item = await catalog.GetForDetailAsync(slug, scope, cancellationToken);
        if (item is null)
        {
            var candidate = await redirects.ResolveAsync(routeNamespace, slug, cancellationToken);
            if (candidate is null) return new(null, null, null);
            var target = await catalog.GetForDetailByIdAsync(candidate.ContentKey, scope, cancellationToken);
            if (target is null || ContextTag(target, requestedContext, fallbackContext) is null
                || string.Equals(target.Slug, slug, StringComparison.Ordinal))
                return new(null, null, null);
            return new(null, null, target.Slug);
        }

        var contextTag = ContextTag(item, requestedContext, fallbackContext);
        return contextTag is null ? new(null, null, null) : new(item, contextTag, null);
    }

    /// <summary>Creates the presentation model only from a previously authorized detail result.</summary>
    public ContentDetailViewModel Present(ContentPublicationResult result, ContentReadScope scope,
        IEnumerable<ContentNavigationLink> backLinks, string? sameApplicationHost = null,
        string? editHref = null)
    {
        if (result.Item is null || result.ContextTag is null)
            throw new ArgumentException("A visible detail result is required.", nameof(result));
        return new ContentDetailViewModel
        {
            Item = result.Item,
            ContextTag = result.ContextTag,
            RenderedBodyHtml = renderer.Render(result.Item.BodyFormat, result.Item.Body, sameApplicationHost),
            BackLinks = backLinks.ToList(),
            IsDevelopmentVisibilityOverride = scope.IsSyntheticPreview && !result.Item.IsVisibleInMode(scope.ActiveModeId),
            IsDevelopmentPreview = scope.IsSyntheticPreview,
            EditHref = editHref
        };
    }

    private static string? ContextTag(ContentItem item, string requested, string? fallback) =>
        item.HasTag(requested) ? requested :
        fallback is not null && item.HasTag(fallback) ? fallback : null;
}
