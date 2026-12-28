using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;

namespace Toolsemble.Identity;

/// <summary>
/// Removes Trusted Access-only global role claims from public requests while preserving any
/// non-privileged authority those roles inherit. The underlying Identity assignments remain
/// unchanged: Owner/Admin/Dev stay unavailable publicly, while safe inherited global and scoped
/// capabilities remain available.
/// </summary>
public class PublicPrivilegeClaimsTransformation : IClaimsTransformation
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly Func<HttpContext, bool> _hasTrustedAccess;
    private readonly Func<IEnumerable<string>> _registeredModeIds;
    private readonly FrameworkRoleHierarchy _hierarchy;
    private readonly ScopedRolePolicy _scopedRoles;

    public PublicPrivilegeClaimsTransformation(
        IHttpContextAccessor httpContextAccessor,
        Func<HttpContext, bool> hasTrustedAccess,
        Func<IEnumerable<string>> registeredModeIds,
        FrameworkRoleHierarchy hierarchy, ScopedRolePolicy scopedRoles)
    {
        _httpContextAccessor = httpContextAccessor;
        _hasTrustedAccess = hasTrustedAccess;
        _registeredModeIds = registeredModeIds;
        _hierarchy = hierarchy;
        _scopedRoles = scopedRoles;
    }

    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext is not null
            && _hasTrustedAccess(httpContext))
        {
            return Task.FromResult(principal);
        }

        var transformed = new ClaimsPrincipal(
            principal.Identities.Select(identity => new ClaimsIdentity(identity)));

        foreach (var identity in transformed.Identities)
        {
            var privilegedRoleClaims = identity.Claims
                .Where(claim => string.Equals(claim.Type, identity.RoleClaimType, StringComparison.Ordinal)
                    && FrameworkAccountRoles.TrustedPrivileged.Contains(claim.Value, StringComparer.Ordinal))
                .ToList();

            var safeInheritedRoles = privilegedRoleClaims
                .SelectMany(claim => _hierarchy.GetInheritedGlobalRoles(claim.Value))
                .Where(role => !FrameworkAccountRoles.TrustedPrivileged.Contains(role, StringComparer.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            foreach (var role in safeInheritedRoles)
            {
                if (!identity.HasClaim(identity.RoleClaimType, role))
                {
                    identity.AddClaim(new Claim(identity.RoleClaimType, role));
                }
            }

            foreach (var claim in privilegedRoleClaims)
            {
                identity.RemoveClaim(claim);
            }
        }

        // A trusted global role can inherit a safe mode-scoped capability. Materialize any such
        // authority that was lost when trusted-only role claims were stripped. This keeps the
        // public principal semantically equivalent for safe scoped roles without exposing the
        // privileged global role itself. Resolve registered modes dynamically so future modes do
        // not require another hard-coded identity rule.
        var targetIdentity = transformed.Identities.FirstOrDefault(identity => identity.IsAuthenticated)
            ?? transformed.Identities.FirstOrDefault();
        if (targetIdentity is not null)
        {
            foreach (var modeId in _registeredModeIds())
            {
                foreach (var scopedRole in _scopedRoles.ForScope(modeId))
                {
                    if (_hierarchy.PrincipalHasScopedRole(principal, modeId, scopedRole)
                        && !_hierarchy.PrincipalHasScopedRole(transformed, modeId, scopedRole))
                    {
                        targetIdentity.AddClaim(new Claim(
                            AccountClaimTypes.ScopedRole,
                            $"{modeId}:{scopedRole}"));
                    }
                }
            }
        }

        return Task.FromResult(transformed);
    }
}
