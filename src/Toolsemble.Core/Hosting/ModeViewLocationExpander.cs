using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Razor;

namespace Toolsemble.Core.Hosting;

/// <summary>
/// Gives an active normal mode first chance to supply complete MVC views without making
/// controllers or the shared Razor engine branch on named modes.
/// </summary>
public class ModeViewLocationExpander(Func<HttpContext, string?> activeViewFolder) : IViewLocationExpander
{
    private const string ViewFolderKey = "site-mode-view-folder";

    public void PopulateValues(ViewLocationExpanderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Values[ViewFolderKey] =
            activeViewFolder(context.ActionContext.HttpContext)
            ?? string.Empty;
    }

    public IEnumerable<string> ExpandViewLocations(
        ViewLocationExpanderContext context,
        IEnumerable<string> viewLocations)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(viewLocations);

        if (!context.Values.TryGetValue(ViewFolderKey, out var viewFolder)
            || string.IsNullOrWhiteSpace(viewFolder))
        {
            return viewLocations;
        }

        return GetModeLocations(viewFolder).Concat(viewLocations);
    }

    private static IEnumerable<string> GetModeLocations(string viewFolder)
    {
        yield return $"/Views/SiteModes/{viewFolder}/{{1}}/{{0}}.cshtml";
        yield return $"/Views/SiteModes/{viewFolder}/Shared/{{0}}.cshtml";
    }
}
