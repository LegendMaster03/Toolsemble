using Microsoft.AspNetCore.Mvc;
using Toolsemble.Content;
using Toolsemble.Core.Hosting;

namespace Toolsemble.Web.Controllers;

/// <summary>Normal article details use the shared publication controller; no editor privileges are assumed.</summary>
public sealed class ContentController(ContentPublicationService publication,
    IContentReadScopeAccessor scope, ModeHostingOptions hosting)
    : ContentPublicationControllerBase(publication, scope)
{
    [HttpGet("/articles/{slug}")]
    public Task<IActionResult> ArticleDetail(string slug, CancellationToken cancellationToken) =>
        ResolveDetailAsync(slug, "articles", ContentTags.Article,
            (_, _) => [new ContentNavigationLink { Text = "Back to articles", Href = "/articles" }],
            readScope => readScope.ActiveModeId is { } mode && hosting.TryGetCanonicalHost(mode, out var host) ? host : null,
            _ => Task.FromResult<string?>(null), null, cancellationToken);
}
