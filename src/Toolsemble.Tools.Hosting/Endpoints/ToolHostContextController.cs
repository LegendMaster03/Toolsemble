using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Toolsemble.Tools.Hosting;

/// <summary>
/// Builds the browser-visible bootstrap context for an enabled Tool application.
/// Registration, mode visibility, integration version, and authentication are
/// checked before publishing context; service registrations have no such route.
/// </summary>
[Route("tool-host")]
public sealed class ToolHostContextController : ControllerBase
{
    private readonly IToolRegistry _toolRegistry;
    private readonly IToolRequestModeResolver _modeResolver;
    private readonly FrameworkToolAccessPolicy _access;

    public ToolHostContextController(IToolRegistry toolRegistry, IToolRequestModeResolver modeResolver, FrameworkToolAccessPolicy access)
    {
        _toolRegistry = toolRegistry;
        _modeResolver = modeResolver;
        _access = access;
    }

    [AllowAnonymous]
    [HttpGet("{slug}/context")]
    public async Task<IActionResult> GetContext(
        string slug,
        [FromQuery] string? toolRoute,
        CancellationToken cancellationToken)
    {
        var tool = await _toolRegistry.GetBySlugAsync(slug, cancellationToken);
        var modeId = _modeResolver.ResolveMode(HttpContext);
        if (tool is null
            || tool.Kind != ToolKind.Application
            || string.IsNullOrWhiteSpace(tool.Slug)
            || !tool.Enabled
            || !_access.IsVisibleInMode(tool, modeId))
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

        Response.Headers["Cache-Control"] = "no-store";

        ToolHostUserContext? userContext = null;
        if (User.Identity?.IsAuthenticated == true)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrWhiteSpace(userId))
            {
                userContext = new ToolHostUserContext
                {
                    Id = userId,
                    DisplayName = User.FindFirstValue(AccountClaimTypes.DisplayName)
                        ?? User.Identity.Name
                        ?? string.Empty
                };
            }
        }

        return Ok(new ToolHostContext
        {
            ToolSlug = tool.Slug,
            SiteMode = modeId!,
            ApiBaseUrl = $"/tool-host/{tool.Slug}/api",
            ToolBasePath = $"/tools/{tool.Slug}",
            ToolRoute = NormalizeToolRoute(toolRoute),
            User = userContext
        });
    }

    private static string NormalizeToolRoute(string? toolRoute)
    {
        if (string.IsNullOrWhiteSpace(toolRoute) || string.Equals(toolRoute, "/", StringComparison.Ordinal))
        {
            return "/";
        }

        return toolRoute.StartsWith("/", StringComparison.Ordinal)
            ? toolRoute
            : $"/{toolRoute}";
    }
}
