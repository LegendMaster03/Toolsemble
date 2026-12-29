using System.Security.Claims;

namespace Toolsemble.Tools.Hosting;

/// <summary>Builds authoritative account and target-scoped Tool contexts. Structural registration
/// and capability authorization remain the caller's responsibility; application release access is
/// checked again at the target boundary.</summary>
public sealed class FrameworkToolAuthenticationContextFactory(
    FrameworkRoleHierarchy roles,
    ScopedRolePolicy scopedRoles,
    FrameworkToolAccessPolicy access,
    IToolRegistry registry)
{
    public FrameworkToolAuthenticationContext? Create(ToolRegistration tool, ClaimsPrincipal principal, string siteMode)
    {
        var id = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(id, out _)) return null;

        return new FrameworkToolAuthenticationContext
        {
            ToolKey = tool.Key,
            ToolSlug = tool.Slug,
            SiteMode = siteMode,
            User = new ToolHostUserContext
            {
                Id = id!,
                DisplayName = principal.FindFirstValue(AccountClaimTypes.DisplayName)
                    ?? principal.Identity?.Name ?? string.Empty
            },
            GlobalRoles = roles.GlobalRoleNames.Where(role => roles.PrincipalHasGlobalRole(principal, role))
                .OrderBy(role => role, StringComparer.Ordinal).ToArray(),
            ScopedRoles = scopedRoles.ForScope(siteMode)
                .Where(role => roles.PrincipalHasScopedRole(principal, siteMode, role))
                .OrderBy(role => role, StringComparer.Ordinal).ToArray()
        };
    }

    public async Task<FrameworkToolAuthenticationContext?> CreateTargetScopedAsync(
        ToolRegistration target,
        FrameworkToolAuthenticationContext source,
        bool ordinaryDelegation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        var sourceTool = await registry.GetByKeyAsync(source.RegistrationKey, cancellationToken);
        if (sourceTool?.Kind == ToolKind.Application && !access.CanAccessFromHostContext(sourceTool, source))
            return null;
        if (target.Kind == ToolKind.Application && !access.CanAccessFromHostContext(target, source))
            return null;
        if (!Guid.TryParse(source.User.Id, out _)) return null;

        return new FrameworkToolAuthenticationContext
        {
            ToolKey = target.Key,
            ToolSlug = target.Slug,
            DelegatedFromToolKey = ordinaryDelegation ? source.RegistrationKey : null,
            DelegatedFromToolSlug = ordinaryDelegation ? source.ToolSlug : null,
            PrivateTunnelSourceToolKey = ordinaryDelegation ? null : source.RegistrationKey,
            PrivateTunnelSourceToolSlug = ordinaryDelegation ? null : source.ToolSlug,
            SiteMode = source.SiteMode,
            User = new ToolHostUserContext { Id = source.User.Id, DisplayName = source.User.DisplayName },
            GlobalRoles = source.GlobalRoles.ToArray(),
            ScopedRoles = source.ScopedRoles.ToArray()
        };
    }
}
