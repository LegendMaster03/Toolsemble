using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace Toolsemble.Tools.Hosting;

/// <summary>Shared application and authenticated-user boundary for standard Tool endpoints
/// and optional installation-owned API extensions.</summary>
public abstract class ToolHostRequestControllerBase(
    IToolRegistry registry, IToolRequestModeResolver modeResolver, FrameworkToolAccessPolicy accessPolicy) : ControllerBase
{
    protected IToolRegistry ToolRegistry { get; } = registry;
    protected IToolRequestModeResolver ModeResolver { get; } = modeResolver;
    protected FrameworkToolAccessPolicy AccessPolicy { get; } = accessPolicy;

    protected async Task<(ToolRegistration? Tool, string? UserId, IActionResult? Result)>
        ResolveToolAndUserAsync(string slug, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var tool = await ResolveAvailableToolAsync(slug, cancellationToken);
        if (tool is null)
        {
            return (null, null, NotFound());
        }

        if (ToolIntegrationContractPolicy.GetUnsupportedReason(tool) is { } contractError)
        {
            return (
                tool,
                null,
                Problem(
                    title: "Unsupported tool integration contract",
                    detail: contractError,
                    statusCode: StatusCodes.Status503ServiceUnavailable));
        }

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return (tool, null, Challenge());
        }

        return (tool, userId, null);
    }

    protected async Task<ToolRegistration?> ResolveAvailableToolAsync(
        string slug,
        CancellationToken cancellationToken)
    {
        var tool = await ToolRegistry.GetBySlugAsync(slug, cancellationToken);
        var modeId = ModeResolver.ResolveMode(HttpContext);
        return tool is not null
            && tool.Kind == ToolKind.Application
            && !string.IsNullOrWhiteSpace(tool.Slug)
            && tool.Enabled
            && AccessPolicy.IsVisibleInMode(tool, modeId)
            ? tool
            : null;
    }

}
