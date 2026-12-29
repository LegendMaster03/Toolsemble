namespace Toolsemble.Content;

/// <summary>Resolves a historical slug to a candidate identity; publication must recheck the current scope.</summary>
public interface IContentRedirectService
{
    Task<ContentRedirectTarget?> ResolveAsync(
        string routeNamespace,
        string slug,
        CancellationToken cancellationToken = default);
}
