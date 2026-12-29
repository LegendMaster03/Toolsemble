using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Toolsemble.Identity;

/// <summary>
/// Materializes account display information and recognized inherited roles
/// into the Identity principal. A later trusted-access transformation controls
/// which privileged claims survive on public requests.
/// </summary>
public class FrameworkAccountClaimsPrincipalFactory<TUser>
    : UserClaimsPrincipalFactory<TUser, IdentityRole<Guid>> where TUser : class, IFrameworkAccount
{
    private readonly UserManager<TUser> _userManager;
    private readonly FrameworkRoleHierarchy _hierarchy;

    public FrameworkAccountClaimsPrincipalFactory(
        UserManager<TUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        IOptions<IdentityOptions> optionsAccessor, FrameworkRoleHierarchy hierarchy)
        : base(userManager, roleManager, optionsAccessor)
    {
        _userManager = userManager;
        _hierarchy = hierarchy;
    }

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(TUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(AccountClaimTypes.DisplayName, user.DisplayName));

        var directRoles = await _userManager.GetRolesAsync(user);
        var recognizedGlobalRoles = directRoles
            .Where(role => _hierarchy.GlobalRoleNames.Contains(role, StringComparer.Ordinal))
            .ToArray();

        // Stored Identity roles can outlive their authorization definition. Ignore retired or
        // otherwise unknown role names here so removing a global role does not break sign-in for
        // accounts that still carry the old database assignment.

        // Materialize inherited Trusted Access roles that existing ASP.NET authorization
        // policies require as role claims. On public requests the claims transformation strips
        // those Trusted-only roles while preserving any non-privileged role they inherit, such
        // as Global Editor, so safe editor authority remains available without exposing Admin,
        // Owner, or Dev authority.
        foreach (var directRole in recognizedGlobalRoles)
        {
            foreach (var inheritedRole in _hierarchy.GetInheritedGlobalRoles(directRole))
            {
                if (FrameworkAccountRoles.TrustedPrivileged.Contains(inheritedRole, StringComparer.Ordinal)
                    && !identity.HasClaim(identity.RoleClaimType, inheritedRole))
                {
                    identity.AddClaim(new Claim(identity.RoleClaimType, inheritedRole));
                }
            }
        }

        // Directly assigned non-trusted global roles may safely materialize their
        // inherited scoped capabilities. The hierarchy is the source of truth.
        foreach (var directRole in recognizedGlobalRoles.Where(role =>
                     !FrameworkAccountRoles.TrustedPrivileged.Contains(role, StringComparer.Ordinal)))
        {
            foreach (var inheritedRole in _hierarchy.GetInheritedScopedRoles(directRole))
            {
                if (inheritedRole.Scope is null || inheritedRole.ScopedRole is null)
                {
                    continue;
                }

                var value = $"{inheritedRole.Scope}:{inheritedRole.ScopedRole}";
                if (!identity.HasClaim(AccountClaimTypes.ScopedRole, value))
                {
                    identity.AddClaim(new Claim(AccountClaimTypes.ScopedRole, value));
                }
            }
        }

        return identity;
    }
}
