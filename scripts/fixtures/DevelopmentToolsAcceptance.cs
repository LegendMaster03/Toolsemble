// Copied only into the disposable package acceptance application after the
// original blank host has proved its privileged routes are absent.
// This fixture listens on loopback and explicitly provides trusted access.
using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Toolsemble.Core.Modes;
using Toolsemble.Identity;
using Toolsemble.Tools;
using Toolsemble.Tools.Hosting;

namespace Toolsemble.Acceptance;

[Route("development/tools")]
public sealed class DevelopmentToolsController(
    IToolRegistry registry,
    IToolHealthService health,
    IToolUpstreamPolicy upstream,
    FrameworkToolAccessPolicy access,
    IReadOnlyList<SiteModeDefinition> modes)
    : FrameworkDevelopmentToolsControllerBase(registry, health, upstream, access)
{
    protected override IReadOnlyList<SiteModeDefinition> NormalModes => modes;
}

public static class DevelopmentToolsAcceptance
{
    private static bool IsLoopback(HttpContext context) =>
        context.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address);

    public static void AddTrustedLoopbackFixture(IServiceCollection services)
    {
        services.AddTransient<IClaimsTransformation>(provider => new PublicPrivilegeClaimsTransformation(
            provider.GetRequiredService<IHttpContextAccessor>(), IsLoopback,
            () => provider.GetRequiredService<IReadOnlyList<SiteModeDefinition>>().Select(mode => mode.Id),
            provider.GetRequiredService<FrameworkRoleHierarchy>(), provider.GetRequiredService<ScopedRolePolicy>()));
        services.AddAuthorization(options => options.AddPolicy(AuthorizationPolicies.DevAccess, policy =>
            policy.RequireAuthenticatedUser().RequireRole(FrameworkAccountRoles.Dev)
                .RequireAssertion(context => context.Resource is HttpContext http && IsLoopback(http))));
    }
}
