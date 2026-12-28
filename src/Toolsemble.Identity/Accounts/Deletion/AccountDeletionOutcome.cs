using Microsoft.AspNetCore.Identity;

namespace Toolsemble.Identity;

/// <summary>Result of a password-confirmed self-service account deletion.</summary>
public enum AccountDeletionOutcomeKind
{
    InvalidAccount,
    InvalidPassword,
    Forbidden,
    Rejected,
    Completed
}

public sealed record AccountDeletionOutcome(AccountDeletionOutcomeKind Kind, string? Message = null);

/// <summary>
/// Optional installed feature cleanup performed inside the account deletion transaction.
/// Implementations must use the same scoped Identity context and must not contact external services.
/// Historical references to the stable account ID remain owned by the installation.
/// </summary>
public interface IAccountDeletionCleanup<TUser> where TUser : IdentityUser<Guid>, IFrameworkManagedAccount
{
    Task ClearAccountAsync(TUser account);
}
