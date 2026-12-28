using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Toolsemble.Core.Modes;

namespace Toolsemble.Identity;

/// <summary>
/// Optional privileged account mutations shared between hosts. A caller must
/// first enforce the installation's trusted administration authorization.
/// Persisted acting-account roles and availability are checked again here;
/// grant, lock and session changes share the Identity database transaction.
/// </summary>
public sealed class FrameworkAccountAdministration<TUser, TContext>(
    UserManager<TUser> users,
    RoleManager<IdentityRole<Guid>> roles,
    FrameworkAdministratorGuard<TUser> administrators,
    FrameworkRoleHierarchy hierarchy,
    ScopedRolePolicy scopedPolicy,
    ISiteModeLookup modes,
    IFrameworkScopedRoleStore<TUser> scopedRoles,
    TContext db)
    where TUser : IdentityUser<Guid>, IFrameworkManagedAccount
    where TContext : IdentityDbContext<TUser, IdentityRole<Guid>, Guid>
{
    public Task<AccountAdministrationOutcome> SetGlobalRoleAsync(TUser? actor, Guid targetId, string role, bool enabled)
    {
        // Owner is never a UI-assignable role, even for another Owner.
        if (!FrameworkAccountRoles.UiAssignable.Contains(role, StringComparer.Ordinal))
            return Task.FromResult(new AccountAdministrationOutcome(AccountAdministrationOutcomeKind.InvalidRequest));

        return MutateAsync(actor, targetId, async (acting, target, actorOwner, targetOwner) =>
        {
            if (hierarchy.TopLevelGlobalRoles.Contains(role, StringComparer.Ordinal) && !actorOwner)
                return new(AccountAdministrationOutcomeKind.Forbidden);

            if (await users.IsInRoleAsync(target, role) == enabled)
                return Completed();

            if (!enabled && !targetOwner && role == FrameworkAccountRoles.Admin
                && await administrators.IsLastActiveAdministratorAsync(target))
                return Reject("The final active administrator role can not be removed.");

            if (enabled && !await roles.RoleExistsAsync(role))
            {
                var created = await roles.CreateAsync(new IdentityRole<Guid>(role));
                if (!created.Succeeded && !await roles.RoleExistsAsync(role))
                    return Reject($"The {role} role could not be initialized.");
            }

            var result = enabled ? await users.AddToRoleAsync(target, role) : await users.RemoveFromRoleAsync(target, role);
            if (!result.Succeeded) return Reject(Describe(result));
            var invalidated = await users.UpdateSecurityStampAsync(target);
            if (!invalidated.Succeeded) return Reject(Describe(invalidated));

            var session = acting.Id != target.Id ? AccountAdministrationSessionAction.None
                : !targetOwner && !enabled && role == FrameworkAccountRoles.Admin
                    ? AccountAdministrationSessionAction.RefreshAndReturnToProfile
                    : AccountAdministrationSessionAction.Refresh;
            return Completed(enabled ? $"{role} role assigned." : $"{role} role removed.", session);
        });
    }

    public Task<AccountAdministrationOutcome> SetScopedRoleAsync(TUser? actor, Guid targetId, string scope, string role, bool enabled)
    {
        // Only normal registered modes and their explicit role policy are valid.
        if (string.IsNullOrWhiteSpace(scope) || !modes.ContainsMode(scope) || !scopedPolicy.IsAllowed(scope, role))
            return Task.FromResult(new AccountAdministrationOutcome(AccountAdministrationOutcomeKind.InvalidRequest));
        return MutateAsync(actor, targetId, async (acting, target, _, _) =>
        {
            var result = await scopedRoles.SetRoleAsync(target, scope, role, enabled);
            return result.Succeeded
                ? Completed(enabled ? $"{scope} {role} role assigned." : $"{scope} {role} role removed.",
                    acting.Id == target.Id ? AccountAdministrationSessionAction.Refresh : AccountAdministrationSessionAction.None)
                : Reject(Describe(result));
        });
    }

    public Task<AccountAdministrationOutcome> LockAsync(TUser? actor, Guid targetId) =>
        MutateAsync(actor, targetId, async (acting, target, _, _) =>
        {
            if (acting.Id == target.Id) return Reject("The current administrator can not lock its own account.");
            if (await administrators.IsLastActiveAdministratorAsync(target))
                return Reject("The final active administrator account can not be locked.");

            var enabled = await users.SetLockoutEnabledAsync(target, true);
            if (!enabled.Succeeded) return Reject(Describe(enabled));
            var locked = await users.SetLockoutEndDateAsync(target, DateTimeOffset.MaxValue);
            if (!locked.Succeeded) return Reject(Describe(locked));
            var invalidated = await users.UpdateSecurityStampAsync(target);
            if (!invalidated.Succeeded) return Reject(Describe(invalidated));
            return Completed("Account locked and existing sessions invalidated.");
        });

    public Task<AccountAdministrationOutcome> UnlockAsync(TUser? actor, Guid targetId) =>
        MutateAsync(actor, targetId, async (_, target, _, _) =>
        {
            var result = await users.SetLockoutEndDateAsync(target, null);
            return result.Succeeded ? Completed("Account unlocked.") : Reject(Describe(result));
        });

    public Task<AccountAdministrationOutcome> InvalidateSessionsAsync(TUser? actor, Guid targetId) =>
        MutateAsync(actor, targetId, async (acting, target, _, _) =>
        {
            var result = await users.UpdateSecurityStampAsync(target);
            return result.Succeeded
                ? Completed("Existing sessions invalidated.", acting.Id == target.Id
                    ? AccountAdministrationSessionAction.ReturnToLogin : AccountAdministrationSessionAction.None)
                : Reject(Describe(result));
        });

    private async Task<AccountAdministrationOutcome> MutateAsync(TUser? actor, Guid targetId,
        Func<TUser, TUser, bool, bool, Task<AccountAdministrationOutcome>> apply)
    {
        if (actor is not { DeletedAt: null, IsInteractiveAccount: true })
            return new(AccountAdministrationOutcomeKind.Forbidden);
        try
        {
            // A concurrent role removal, account lock or deletion must not defeat
            // the last-administrator guard. All these mutations use the same isolation
            // level and refuse retryable write conflicts rather than partially commit.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            // The authentication middleware loaded the actor before this transaction.
            // Re-read its availability to avoid acting on a stale lock/deletion state.
            await db.Entry(actor).ReloadAsync();
            if (db.Entry(actor).State == EntityState.Detached)
                return new(AccountAdministrationOutcomeKind.Forbidden);
            var actorOwner = await users.IsInRoleAsync(actor, FrameworkAccountRoles.Owner);
            if (!await administrators.CanSignInAsync(actor)
                || !(actorOwner || await users.IsInRoleAsync(actor, FrameworkAccountRoles.Admin)))
                return new(AccountAdministrationOutcomeKind.Forbidden);

            var target = await users.FindByIdAsync(targetId.ToString());
            if (target is null || target.DeletedAt is not null)
                return new(AccountAdministrationOutcomeKind.NotFound);
            var targetOwner = await users.IsInRoleAsync(target, FrameworkAccountRoles.Owner);
            if (targetOwner && !actorOwner)
                return new(AccountAdministrationOutcomeKind.Forbidden);

            var outcome = await apply(actor, target, actorOwner, targetOwner);
            if (outcome.Kind == AccountAdministrationOutcomeKind.Completed)
                await transaction.CommitAsync();
            return outcome;
        }
        catch (Exception exception) when (IdentityTransactionConflicts.IsRetryable(exception))
        {
            return Reject("The account changed while the operation was being processed. Please reload and try again.");
        }
    }

    private static string Describe(IdentityResult result) => string.Join(" ", result.Errors.Select(error => error.Description));
    private static AccountAdministrationOutcome Reject(string message) => new(AccountAdministrationOutcomeKind.Rejected, message);
    private static AccountAdministrationOutcome Completed(string? message = null,
        AccountAdministrationSessionAction session = AccountAdministrationSessionAction.None) =>
        new(AccountAdministrationOutcomeKind.Completed, message, session);
}
