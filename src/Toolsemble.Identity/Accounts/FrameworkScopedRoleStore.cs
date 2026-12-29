using Toolsemble.Core.Modes;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;

namespace Toolsemble.Identity;

public interface IFrameworkScopedRoleStore<TUser> where TUser : class
{
    Task<IReadOnlySet<string>> GetRolesAsync(TUser user, string scope);
    Task<bool> HasRoleAsync(TUser user, string scope, string role);
    Task<IdentityResult> SetRoleAsync(TUser user, string scope, string role, bool enabled);
}

/// <summary>
/// Reads and writes mode-scoped role claims on shared Identity accounts.
/// Scopes must correspond to registered normal modes; claims do not grant
/// permission to the synthetic Development or fallback runtime states.
/// </summary>
public class FrameworkScopedRoleStore<TUser> : IFrameworkScopedRoleStore<TUser> where TUser : class
{
    private readonly UserManager<TUser> _userManager;
    private readonly ISiteModeLookup _siteModeRegistry;
    private readonly ScopedRolePolicy _policy;

    public FrameworkScopedRoleStore(
        UserManager<TUser> userManager,
        ISiteModeLookup siteModeRegistry, ScopedRolePolicy policy)
    {
        _userManager = userManager;
        _siteModeRegistry = siteModeRegistry;
        _policy = policy;
    }

    public async Task<IReadOnlySet<string>> GetRolesAsync(TUser user, string scope)
    {
        ValidateScope(scope);
        var prefix = $"{scope}:";
        var claims = await _userManager.GetClaimsAsync(user);
        return claims
            .Where(claim => claim.Type == AccountClaimTypes.ScopedRole
                && claim.Value.StartsWith(prefix, StringComparison.Ordinal))
            .Select(claim => claim.Value[prefix.Length..])
            .Where(role => _policy.IsAllowed(scope, role))
            .ToHashSet(StringComparer.Ordinal);
    }

    public async Task<bool> HasRoleAsync(TUser user, string scope, string role)
    {
        ValidateScope(scope);
        ValidateRole(scope, role);
        var claimValue = BuildClaimValue(scope, role);
        var claims = await _userManager.GetClaimsAsync(user);
        return claims.Any(claim => claim.Type == AccountClaimTypes.ScopedRole
            && string.Equals(claim.Value, claimValue, StringComparison.Ordinal));
    }

    public async Task<IdentityResult> SetRoleAsync(
        TUser user,
        string scope,
        string role,
        bool enabled)
    {
        ValidateScope(scope);
        if (!_policy.IsAllowed(scope, role))
        {
            return IdentityResult.Failed(new IdentityError
            {
                Code = "InvalidScopedRole",
                Description = $"The {role} role is not available for scope '{scope}'."
            });
        }

        var claim = new Claim(AccountClaimTypes.ScopedRole, BuildClaimValue(scope, role));
        var currentlyEnabled = await HasRoleAsync(user, scope, role);
        if (currentlyEnabled == enabled)
        {
            return IdentityResult.Success;
        }

        var result = enabled
            ? await _userManager.AddClaimAsync(user, claim)
            : await _userManager.RemoveClaimAsync(user, claim);
        if (!result.Succeeded)
        {
            return result;
        }

        return await _userManager.UpdateSecurityStampAsync(user);
    }

    private static string BuildClaimValue(string scope, string role) => $"{scope}:{role}";

    private void ValidateScope(string scope)
    {
        if (!_siteModeRegistry.ContainsMode(scope))
        {
            throw new ArgumentOutOfRangeException(nameof(scope), scope, "Unknown account role scope.");
        }
    }

    private void ValidateRole(string scope, string role)
    {
        if (!_policy.IsAllowed(scope, role))
        {
            throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown scoped account role.");
        }
    }
}
