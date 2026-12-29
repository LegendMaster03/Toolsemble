using System.Security.Claims;

namespace Toolsemble.Tools.Hosting;

public enum ToolApplicationAccessDecision
{
    Allowed,
    Unavailable,
    ReleaseAudienceDenied,
    AuthenticationRequired
}

/// <summary>
/// Authoritative access policy for user-facing application execution. Discovery surfaces may
/// apply additional indexing/listing rules, but opening, bootstrapping, loading, or calling an
/// application must first satisfy this policy.
/// </summary>
public sealed class FrameworkToolAccessPolicy(FrameworkRoleHierarchy roles, string? legacyDefaultMode = null)
{
    public ToolApplicationAccessDecision Evaluate(
        ToolRegistration? tool,
        string? modeId,
        ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        if (tool is null
            || tool.Kind != ToolKind.Application
            || !ToolPublicRoute.CanBuild(tool)
            || !tool.Enabled
            || !IsVisibleInMode(tool, modeId))
        {
            return ToolApplicationAccessDecision.Unavailable;
        }

        if (!CanUseReleaseAudience(tool, modeId, principal))
        {
            return ToolApplicationAccessDecision.ReleaseAudienceDenied;
        }

        if (principal.Identity?.IsAuthenticated != true && !tool.AllowAnonymous)
        {
            return ToolApplicationAccessDecision.AuthenticationRequired;
        }

        return ToolApplicationAccessDecision.Allowed;
    }

    /// <summary>
    /// Applies the application release-audience and mode boundary to an authenticated Tool Host
    /// context used for Tool-to-Tool delegation or private tunnel target scoping. Structural
    /// availability remains the calling boundary's responsibility. Service registrations
    /// deliberately use their separate service/delegation policy and do not call this method.
    /// </summary>
    public bool CanAccessFromHostContext(
        ToolRegistration tool,
        FrameworkToolAuthenticationContext context)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(context);

        return tool.Kind == ToolKind.Application
            && IsVisibleInMode(tool, context.SiteMode)
            && CanUseReleaseAudience(tool, context);
    }

    /// <summary>
    /// Any application response whose availability depends on account state or release audience
    /// must not be reusable from a shared/public cache.
    /// </summary>
    public static bool RequiresPrivateNoStore(ToolRegistration tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return tool.Kind == ToolKind.Application
            && (tool.ReleaseAudience != ToolReleaseAudience.Public || !tool.AllowAnonymous);
    }

    public bool IsVisibleInMode(ToolRegistration tool, string? modeId)
    {
        if (string.IsNullOrWhiteSpace(modeId))
        {
            return false;
        }

        return GetEffectiveModeIds(tool).Contains(modeId, StringComparer.Ordinal);
    }

    public bool IsVisibleToUser(
        ToolRegistration tool,
        string? modeId,
        ClaimsPrincipal principal) =>
        Evaluate(tool, modeId, principal)
            == ToolApplicationAccessDecision.Allowed
        && (principal.Identity?.IsAuthenticated == true
            || IsPubliclyDiscoverable(tool, modeId));

    /// <summary>
    /// Returns whether an application is intentionally public, anonymously reachable, and
    /// configured well enough to serve its public route in the supplied site mode. Search
    /// discovery surfaces must use this narrower policy instead of user-specific visibility so
    /// Development, Testing, account-required, disabled, unsupported, incomplete, and service
    /// registrations never leak into public indexes or sitemaps.
    /// </summary>
    public bool IsPubliclyDiscoverable(ToolRegistration tool, string? modeId) =>
        tool.Kind == ToolKind.Application
        && ToolPublicRoute.CanBuild(tool)
        && tool.Enabled
        && tool.ReleaseAudience == ToolReleaseAudience.Public
        && tool.AllowAnonymous
        && IsVisibleInMode(tool, modeId)
        && ToolIntegrationContractPolicy.IsSupported(tool)
        && HasPublicRouteConfiguration(tool);

    public bool CanUseReleaseAudience(
        ToolRegistration tool,
        string? modeId,
        ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(principal);

        if (tool.Kind != ToolKind.Application || string.IsNullOrWhiteSpace(modeId))
        {
            return false;
        }

        return tool.ReleaseAudience switch
        {
            ToolReleaseAudience.Development =>
                principal.Identity?.IsAuthenticated == true
                && roles.PrincipalHasGlobalRole(principal, FrameworkAccountRoles.Dev),
            ToolReleaseAudience.Testing =>
                principal.Identity?.IsAuthenticated == true
                && roles.PrincipalHasScopedRole(
                    principal,
                    modeId,
                    FrameworkAccountRoles.Tester),
            ToolReleaseAudience.Public => true,
            _ => false
        };
    }

    public bool CanUseReleaseAudience(
        ToolRegistration tool,
        FrameworkToolAuthenticationContext context)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(context);

        if (tool.Kind != ToolKind.Application || string.IsNullOrWhiteSpace(context.SiteMode))
        {
            return false;
        }

        return tool.ReleaseAudience switch
        {
            ToolReleaseAudience.Development =>
                context.GlobalRoles.Contains(FrameworkAccountRoles.Dev, StringComparer.Ordinal),
            ToolReleaseAudience.Testing =>
                context.ScopedRoles.Contains(FrameworkAccountRoles.Tester, StringComparer.Ordinal)
                || context.GlobalRoles.Contains(FrameworkAccountRoles.Dev, StringComparer.Ordinal),
            ToolReleaseAudience.Public => true,
            _ => false
        };
    }

    public IReadOnlyList<string> GetEffectiveModeIds(ToolRegistration tool)
    {
        ArgumentNullException.ThrowIfNull(tool);

        // Empty mode lists deny access unless an installation explicitly supplies a legacy fallback.
        return tool.Modes is { Count: > 0 }
            ? tool.Modes
            : string.IsNullOrWhiteSpace(legacyDefaultMode) ? [] : [legacyDefaultMode];
    }

    private static bool HasPublicRouteConfiguration(ToolRegistration tool)
    {
        if (!ToolUpstreamUri.TryBuild(tool, "/", QueryString.Empty, out _))
        {
            return false;
        }

        return tool.IntegrationType switch
        {
            ToolIntegrationType.EmbeddedModule =>
                !string.IsNullOrWhiteSpace(tool.FrontendEntryPoint)
                && tool.FrontendEntryPoint.StartsWith("/", StringComparison.Ordinal)
                && ToolUpstreamUri.TryBuild(tool, tool.FrontendEntryPoint, QueryString.Empty, out _),
            ToolIntegrationType.ProxiedApplication => true,
            _ => false
        };
    }
}
