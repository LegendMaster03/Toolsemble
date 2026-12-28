using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Toolsemble.Identity;

/// <summary>
/// Standard self-service deletion removes credentials and replaces identifying
/// account properties with a non-deliverable tombstone. The primary key remains
/// available for historical content and ownership references. Installed features
/// explicitly contribute additional transactional cleanup, not arbitrary cascades.
/// </summary>
public sealed class FrameworkAccountDeletionService<TUser, TContext>(
    UserManager<TUser> users,
    FrameworkAdministratorGuard<TUser> administrators,
    TContext db,
    IEnumerable<IAccountDeletionCleanup<TUser>> cleanup)
    where TUser : IdentityUser<Guid>, IFrameworkManagedAccount
    where TContext : IdentityDbContext<TUser, IdentityRole<Guid>, Guid>
{
    public async Task<AccountDeletionOutcome> DeleteAsync(TUser? user, string password)
    {
        if (user is not { DeletedAt: null, IsInteractiveAccount: true })
            return new(AccountDeletionOutcomeKind.InvalidAccount);
        if (string.IsNullOrEmpty(password) || !await users.CheckPasswordAsync(user, password))
            return new(AccountDeletionOutcomeKind.InvalidPassword, "The password is incorrect.");

        return await DeleteCoreAsync(user, actor: null);
    }

    /// <summary>
    /// The host must gate this operation with its trusted administration policy.
    /// Independently verify the acting Identity account and reject owner or self
    /// deletion. Both administrative and self-service deletion use identical cleanup.
    /// </summary>
    public Task<AccountDeletionOutcome> DeleteAdministrativelyAsync(TUser? actor, TUser? target)
    {
        if (actor is not { DeletedAt: null, IsInteractiveAccount: true })
            return Task.FromResult(new AccountDeletionOutcome(AccountDeletionOutcomeKind.Forbidden));
        if (target is null || target.DeletedAt is not null)
            return Task.FromResult(new AccountDeletionOutcome(AccountDeletionOutcomeKind.InvalidAccount));
        return DeleteCoreAsync(target, actor);
    }

    private async Task<AccountDeletionOutcome> DeleteCoreAsync(TUser user, TUser? actor)
    {
        try
        {
            // Read the administrator guard inside the same serializable transaction as
            // deletion. On PostgreSQL competing final-admin deletions can not both commit.
            // SQLite serializes the write transaction.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            if (actor is not null && (!await administrators.CanSignInAsync(actor)
                || !(await users.IsInRoleAsync(actor, FrameworkAccountRoles.Owner)
                    || await users.IsInRoleAsync(actor, FrameworkAccountRoles.Admin))))
                return new(AccountDeletionOutcomeKind.Forbidden);
            if (await users.IsInRoleAsync(user, FrameworkAccountRoles.Owner))
                return actor is null
                    ? Reject("Owner accounts can not be deleted through the UI. Remove the Owner role server-side first.")
                    : new(AccountDeletionOutcomeKind.Forbidden);
            if (actor is not null && actor.Id == user.Id)
                return Reject("Use Account settings to delete your own account.");
            if (await administrators.IsLastActiveAdministratorAsync(user))
                return Reject("The final active administrator account can not be deleted. Assign Admin to another active account first.");

            foreach (var login in await users.GetLoginsAsync(user))
            {
                var result = await users.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey);
                if (!result.Succeeded) return Reject("Linked accounts could not be removed. The account was not deleted.");
            }

            // Tokens include external display names, pending link nonces, authenticator
            // secrets and recovery codes. Delete the complete token set for this user,
            // including entries belonging to providers no longer installed.
            var tokens = await db.UserTokens.Where(token => token.UserId == user.Id).ToListAsync();
            db.UserTokens.RemoveRange(tokens);
            foreach (var participant in cleanup)
                await participant.ClearAccountAsync(user);
            await db.SaveChangesAsync();

            var deletedAt = DateTimeOffset.UtcNow;
            var tombstone = $"deleted-{user.Id:N}@deleted.invalid";
            user.DeletedAt = deletedAt;
            user.DisplayName = "Deleted account";
            user.Email = tombstone;
            user.NormalizedEmail = users.NormalizeEmail(tombstone);
            user.EmailConfirmed = false;
            user.UserName = tombstone;
            user.NormalizedUserName = users.NormalizeName(tombstone);
            user.PhoneNumber = null;
            user.PhoneNumberConfirmed = false;
            user.PasswordHash = null;
            user.TwoFactorEnabled = false;
            user.LockoutEnabled = true;
            user.LockoutEnd = deletedAt.AddYears(100);
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            var update = await users.UpdateAsync(user);
            if (!update.Succeeded)
                return Reject(string.Join(" ", update.Errors.Select(error => error.Description)));

            await transaction.CommitAsync();
            return new(AccountDeletionOutcomeKind.Completed);
        }
        catch (Exception exception) when (IsConcurrentWrite(exception))
        {
            return Reject("The account changed while deletion was being processed. Please reload and try again.");
        }
    }

    // The provider already rolls back the serializable transaction; report only
    // retryable concurrency failures, and let unexpected database errors surface.
    private static bool IsConcurrentWrite(Exception error) =>
        error is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure }
            or PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected }
            or SqliteException { SqliteErrorCode: 5 or 6 }
            or DbUpdateConcurrencyException
        || (error.InnerException is not null && IsConcurrentWrite(error.InnerException));

    private static AccountDeletionOutcome Reject(string message) => new(AccountDeletionOutcomeKind.Rejected, message);
}
