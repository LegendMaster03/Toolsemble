// Disposable independent Tool endpoint for the package acceptance test.
// Production Tools make their own resource-specific authorization decisions.
using Microsoft.AspNetCore.Mvc;
using Toolsemble.Tools;

namespace Toolsemble.Acceptance;

[Route("authenticated-identity")]
public sealed class AuthenticatedToolAcceptanceController(
    IToolAuthenticationClient<FrameworkToolAuthenticationContext> tickets) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var contexts = await Task.WhenAll(
            tickets.AuthenticateAsync(Request, cancellationToken),
            tickets.AuthenticateAsync(Request, cancellationToken));
        if (contexts[0].Status == ToolAuthenticationStatus.HostUnavailable)
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (contexts.Any(result => result.Status != ToolAuthenticationStatus.Authenticated))
            return Unauthorized();
        if (!ReferenceEquals(contexts[0].Context, contexts[1].Context))
            return StatusCode(StatusCodes.Status500InternalServerError);

        var context = contexts[0].Context!;
        Response.Headers.CacheControl = "no-store";
        return Ok(new
        {
            userId = context.User.Id,
            toolKey = context.RegistrationKey,
            siteMode = context.SiteMode
        });
    }
}

public static class AuthenticatedToolAcceptance
{
    public static void Install(IServiceCollection services, string hostOrigin)
    {
        services.AddToolsembleAuthenticationClient<FrameworkToolAuthenticationContext>(
            new ToolAuthenticationClientOptions(new Uri(hostOrigin), "acceptance-module", "acceptance-module"));
    }
}
