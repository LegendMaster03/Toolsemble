using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Toolsemble.Tools.Hosting;

/// <summary>
/// Discovers and dispatches user-facing Tool applications within the selected
/// normal mode. Registered headless services are excluded from the public
/// Tool list and do not acquire application pages through this controller.
/// </summary>
[Route("tools")]
public sealed class ToolsController : Controller
{
    private readonly IToolRegistry _toolRegistry;
    private readonly IToolRequestModeResolver _modeResolver;
    private readonly FrameworkToolAccessPolicy _access;
    private readonly IToolProxyService _toolProxyService;

    public ToolsController(
        IToolRegistry toolRegistry,
        IToolRequestModeResolver modeResolver,
        FrameworkToolAccessPolicy access,
        IToolProxyService toolProxyService)
    {
        _toolRegistry = toolRegistry;
        _modeResolver = modeResolver;
        _access = access;
        _toolProxyService = toolProxyService;
    }

    [AllowAnonymous]
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var modeId = _modeResolver.ResolveMode(HttpContext);
        var tools = (await _toolRegistry.GetAllAsync(cancellationToken))
            .Where(tool => _access.IsVisibleToUser(
                tool,
                modeId,
                User))
            .ToArray();
        return View(tools);
    }

    [AllowAnonymous]
    [AcceptVerbs("GET", "HEAD")]
    [Route("{slug}")]
    public Task<IActionResult> Details(string slug, CancellationToken cancellationToken) =>
        DispatchAsync(slug, "/", canonicalizeProxiedRoot: true, cancellationToken);

    [AllowAnonymous]
    [AcceptVerbs("POST", "PUT", "PATCH", "DELETE", "OPTIONS")]
    [Route("{slug}")]
    public Task<IActionResult> RootRequest(string slug, CancellationToken cancellationToken) =>
        DispatchAsync(slug, "/", canonicalizeProxiedRoot: false, cancellationToken);

    [AllowAnonymous]
    [AcceptVerbs("GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")]
    [Route("{slug}/{**toolRoute}")]
    public Task<IActionResult> RoutedRequest(
        string slug,
        string? toolRoute,
        CancellationToken cancellationToken) =>
        DispatchAsync(
            slug,
            string.IsNullOrWhiteSpace(toolRoute) ? "/" : $"/{toolRoute}",
            canonicalizeProxiedRoot: false,
            cancellationToken);

    private async Task<IActionResult> DispatchAsync(
        string slug,
        string path,
        bool canonicalizeProxiedRoot,
        CancellationToken cancellationToken)
    {
        var tool = await ResolveAvailableToolAsync(slug, cancellationToken);
        if (tool is null)
        {
            return NotFound();
        }

        if (ToolIntegrationContractPolicy.GetUnsupportedReason(tool) is { } contractError)
        {
            return Problem(
                title: "Unsupported tool integration contract",
                detail: contractError,
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (!tool.AllowAnonymous && User.Identity?.IsAuthenticated != true)
        {
            return Challenge();
        }

        if (tool.IntegrationType == ToolIntegrationType.EmbeddedModule)
        {
            if (!HttpMethods.IsGet(Request.Method) && !HttpMethods.IsHead(Request.Method))
            {
                return NotFound();
            }

            return RenderEmbeddedTool(tool, path);
        }

        if (tool.IntegrationType != ToolIntegrationType.ProxiedApplication)
        {
            return NotFound();
        }

        if (canonicalizeProxiedRoot)
        {
            var requestPath = Request.Path.Value ?? string.Empty;
            if (!requestPath.EndsWith("/", StringComparison.Ordinal))
            {
                return RedirectPreserveMethod($"{ToolPublicRoute.GetPath(tool)}{Request.QueryString}");
            }
        }

        await _toolProxyService.ProxyAsync(HttpContext, tool, path, cancellationToken);
        return new EmptyResult();
    }

    private IActionResult RenderEmbeddedTool(ToolRegistration tool, string toolRoute)
    {
        var toolBasePath = ToolPublicRoute.GetPath(tool);
        var contextUrl = $"/tool-host/{tool.Slug}/context";
        if (!string.Equals(toolRoute, "/", StringComparison.Ordinal))
        {
            contextUrl += $"?toolRoute={Uri.EscapeDataString(toolRoute)}";
        }

        var modeId = _modeResolver.ResolveMode(HttpContext);
        var publiclyDiscoverable = _access.IsPubliclyDiscoverable(tool, modeId);

        ViewData["ToolBasePath"] = toolBasePath;
        ViewData["ToolRoute"] = toolRoute;
        ViewData["ToolContextUrl"] = contextUrl;
        ViewData["MetaTitle"] = tool.DisplayName;
        if (!string.IsNullOrWhiteSpace(tool.Description))
        {
            ViewData["MetaDescription"] = tool.Description.Trim();
        }
        if (!publiclyDiscoverable)
        {
            ViewData["Robots"] = "noindex,nofollow";
        }

        return View("Details", tool);
    }

    private async Task<ToolRegistration?> ResolveAvailableToolAsync(
        string slug,
        CancellationToken cancellationToken)
    {
        var tool = await _toolRegistry.GetBySlugAsync(slug, cancellationToken);
        var modeId = _modeResolver.ResolveMode(HttpContext);
        return tool is not null
            && tool.Kind == ToolKind.Application
            && ToolPublicRoute.CanBuild(tool)
            && tool.Enabled
            && _access.IsVisibleInMode(tool, modeId)
            ? tool
            : null;
    }
}
