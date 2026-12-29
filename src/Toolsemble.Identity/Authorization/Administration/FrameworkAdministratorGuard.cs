using Microsoft.AspNetCore.Identity;

namespace Toolsemble.Identity;

/// <summary>Shared account-availability guard for administrative role, lock and deletion operations.
/// Call inside the mutating operation's transaction where a concurrent change must be excluded.</summary>
public sealed class FrameworkAdministratorGuard<TUser>(
    UserManager<TUser> users,
    SignInManager<TUser> signIn,
    RoleManager<IdentityRole<Guid>> roles)
    where TUser : IdentityUser<Guid>, IFrameworkManagedAccount
{
    /// <summary>Can this human account still sign in? This does not grant it any administrative role.</summary>
    public async Task<bool> CanSignInAsync(TUser user) =>
        user is { DeletedAt: null, IsInteractiveAccount: true }
        && await signIn.CanSignInAsync(user) && !await users.IsLockedOutAsync(user);

    /// <summary>
    /// Check persisted Owner/Admin assignments rather than request claims, which can be
    /// restricted by the current host. Count distinct active human accounts only.
    /// </summary>
    public async Task<bool> IsLastActiveAdministratorAsync(TUser user)
    {
        if (!(await users.IsInRoleAsync(user, FrameworkAccountRoles.Admin)
                || await users.IsInRoleAsync(user, FrameworkAccountRoles.Owner))
            || !await CanSignInAsync(user))
            return false;

        var candidates = new Dictionary<Guid, TUser>();
        foreach (var role in new[] { FrameworkAccountRoles.Owner, FrameworkAccountRoles.Admin })
        {
            if (!await roles.RoleExistsAsync(role)) continue;
            foreach (var candidate in await users.GetUsersInRoleAsync(role))
                candidates[candidate.Id] = candidate;
        }
        var activeCount = 0;
        foreach (var candidate in candidates.Values)
        {
            if (await CanSignInAsync(candidate) && ++activeCount > 1) return false;
        }
        return true;
    }
}
