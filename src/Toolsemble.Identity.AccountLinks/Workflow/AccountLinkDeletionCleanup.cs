using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Toolsemble.Identity.AccountLinks;

/// <summary>
/// Remove per-mode resource activations when the global account is deleted.
/// The standard deletion service removes its Identity logins and tokens.
/// </summary>
internal sealed class AccountLinkDeletionCleanup<TUser, TActivation, TContext>(TContext db)
    : IAccountDeletionCleanup<TUser>
    where TUser : IdentityUser<Guid>, IFrameworkManagedAccount
    where TActivation : FrameworkAccountLinkModeActivation
    where TContext : DbContext
{
    public async Task ClearAccountAsync(TUser account)
    {
        var activations = await db.Set<TActivation>().Where(a => a.UserId == account.Id).ToListAsync();
        db.Set<TActivation>().RemoveRange(activations);
    }
}
