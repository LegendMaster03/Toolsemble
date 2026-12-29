using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace Toolsemble.Tools.Hosting;

/// <summary>Protected browser-to-service gateway. No route is registered by this abstract type;
/// installations must explicitly expose a reviewed service route.</summary>
public abstract class ToolServiceBrowserGatewayControllerBase(
    IToolRegistry toolRegistry, IFrameworkToolAuthenticationContextProvider authenticationContextFactory,
    IToolProxyService toolProxyService, IToolTicketService<FrameworkToolAuthenticationContext> tickets,
    IToolRequestModeResolver modeResolver, FrameworkToolAccessPolicy accessPolicy) : ControllerBase
{
    protected async Task<IActionResult> ProxyApprovedServiceAsync(
        string registrationKey, string? proxyPath,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";

        var tool = await toolRegistry.GetByKeyAsync(registrationKey, cancellationToken);
        var modeId = modeResolver.ResolveMode(HttpContext);
        if (tool is null
            || tool.Kind != ToolKind.Service
            || !tool.Enabled
            || string.IsNullOrWhiteSpace(modeId)
            || !accessPolicy.IsVisibleInMode(tool, modeId)
            || string.IsNullOrWhiteSpace(tool.UpstreamBaseUrl))
        {
            return NotFound();
        }

        var upstreamPath = string.IsNullOrWhiteSpace(proxyPath) ? "/" : $"/{proxyPath}";
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userId))
        {
            if (User.Identity?.IsAuthenticated == true || !tool.AllowAnonymous)
            {
                return Challenge();
            }

            await toolProxyService.ProxyAsync(
                HttpContext,
                tool,
                upstreamPath,
                cancellationToken);
            return new EmptyResult();
        }

        var authenticationContext = await authenticationContextFactory.CreateAsync(
            tool,
            User,
            modeId,
            cancellationToken);
        if (authenticationContext is null)
        {
            return Forbid();
        }

        var ticket = tickets.Issue(authenticationContext);
        var introspectionPath = $"/tool-host/registrations/{tool.Key}/api/introspect";

        await toolProxyService.ProxyAuthenticatedAsync(
            HttpContext,
            tool,
            upstreamPath,
            ticket,
            introspectionPath,
            cancellationToken);
        return new EmptyResult();
    }
}
