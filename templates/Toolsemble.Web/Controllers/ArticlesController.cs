using Microsoft.AspNetCore.Mvc;
using Toolsemble.Content;

namespace Toolsemble.Web.Controllers;

/// <summary>Blank host's public article list, scoped through the shared catalog reader.</summary>
[Route("articles")]
public sealed class ArticlesController(ContentCatalogReader catalog, IContentReadScopeAccessor scope) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await catalog.GetByContextAsync(ContentTags.Article, scope.GetCurrent(), cancellationToken: cancellationToken));
}
