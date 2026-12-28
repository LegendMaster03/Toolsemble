using Microsoft.AspNetCore.Mvc;

namespace Toolsemble.Content;

/// <summary>
/// Common HTTP publication controller. Concrete hosts own route attributes,
/// edit authorization, navigation and presentation. All detail and redirect
/// resolution is delegated to the shared scope-aware publication service.
/// </summary>
public abstract class ContentPublicationControllerBase(
    ContentPublicationService publication,
    IContentReadScopeAccessor scopeAccessor) : Controller
{
    protected async Task<IActionResult> ResolveDetailAsync(
        string slug, string routeNamespace, string requestedContext,
        Func<ContentItem, string, IEnumerable<ContentNavigationLink>> backLinks,
        Func<ContentReadScope, string?> canonicalHost,
        Func<ContentItem, Task<string?>> editHref,
        string? fallbackContext, CancellationToken cancellationToken)
    {
        var scope = scopeAccessor.GetCurrent();
        var result = await publication.ResolveAsync(slug, routeNamespace, requestedContext, scope,
            fallbackContext, cancellationToken);
        if (result.RedirectSlug is { } target)
            return RedirectPermanent($"/{routeNamespace}/{Uri.EscapeDataString(target)}{Request.QueryString}");
        if (result.Item is not { } item || result.ContextTag is not { } contextTag)
            return NotFound();

        if (!item.IsListed) ViewData["Robots"] = "noindex, nofollow";
        ViewData["MetaTitle"] = item.MetaTitle ?? item.GetTitle(contextTag);
        ViewData["MetaDescription"] = item.MetaDescription ?? item.GetSummary(contextTag);
        if (!string.IsNullOrWhiteSpace(item.MetaImage)) ViewData["MetaImage"] = item.MetaImage;

        var model = publication.Present(result, scope, backLinks(item, contextTag),
            canonicalHost(scope), await editHref(item));
        return View("~/Views/Content/Details.cshtml", model);
    }
}
