using System.Security.Claims;

namespace Toolsemble.Identity;

public sealed record ModeAuthorizationScope(string? ActiveModeId, bool IsSynthetic, bool HasTrustedAccess);

/// <summary>Evaluates resolved mode scope without granting synthetic modes their own role scope.</summary>
public static class ScopedRoleAuthorization
{
    public static bool HasRole(ClaimsPrincipal principal, ModeAuthorizationScope scope,
        string role, FrameworkRoleHierarchy hierarchy)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(scope);
        if (principal.Identity?.IsAuthenticated != true)
            return false;
        if (scope.IsSynthetic)
        {
            if (!scope.HasTrustedAccess)
                return false;
            if (role == FrameworkAccountRoles.Editor
                && hierarchy.PrincipalHasGlobalRole(principal, FrameworkAccountRoles.GlobalEditor))
                return true;
        }
        return scope.ActiveModeId is { Length: > 0 } modeId
            && hierarchy.PrincipalHasScopedRole(principal, modeId, role);
    }
}
