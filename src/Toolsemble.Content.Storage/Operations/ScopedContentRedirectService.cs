using Microsoft.EntityFrameworkCore;

namespace Toolsemble.Content.Storage;

public interface IContentRedirectService
{
    Task<ContentRedirectTarget?> ResolveAsync(
        string routeNamespace,
        string slug,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Resolves historical content slugs within an explicit route namespace and
/// the request's effective source composition. Later content sources take
/// precedence when overlapping redirects have been authored. Resolves a candidate identity only;
/// the HTTP caller must verify the destination through the scope-aware catalog before redirecting.
/// </summary>
public class ScopedContentRedirectService : IContentRedirectService
{
    private readonly IContentSourceRegistry _sourceRegistry;
    private readonly IContentReadScopeAccessor _scopeAccessor;
    private readonly Func<string, bool> _isKnownNamespace;

    public ScopedContentRedirectService(
        IContentSourceRegistry sourceRegistry,
        IContentReadScopeAccessor scopeAccessor,
        Func<string, bool>? isKnownNamespace = null)
    {
        _sourceRegistry = sourceRegistry;
        _scopeAccessor = scopeAccessor;
        _isKnownNamespace = isKnownNamespace ?? (name => name == "articles");
    }

    public async Task<ContentRedirectTarget?> ResolveAsync(
        string routeNamespace,
        string slug,
        CancellationToken cancellationToken = default)
    {
        if (!_isKnownNamespace(routeNamespace))
        {
            throw new InvalidOperationException($"Unknown content route namespace '{routeNamespace}'.");
        }

        var normalizedSlug = slug.ToLowerInvariant();
        try
        {
            ContentInputValidator.ValidateKey("Redirect slug", normalizedSlug);
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        var sources = _sourceRegistry.SelectForScope(_scopeAccessor.GetCurrent());

        for (var index = sources.Count - 1; index >= 0; index--)
        {
            await using var context = _sourceRegistry.CreateContext(sources[index].Key);
            var contentKey = await context.Redirects
                .AsNoTracking()
                .Where(redirect => redirect.Namespace == routeNamespace && redirect.Slug == normalizedSlug)
                .Select(redirect => redirect.Page!.ContentKey)
                .SingleOrDefaultAsync(cancellationToken);

            if (contentKey is not null)
            {
                return new ContentRedirectTarget { ContentKey = contentKey };
            }
        }

        return null;
    }

}
