using Microsoft.AspNetCore.Authentication;

namespace Toolsemble.Identity.AccountLinks;

/// <summary>The host maps these outcomes to its own account UI and authentication routes.</summary>
public enum AccountLinkOutcomeKind
{
    NotFound,
    InvalidAccount,
    Rejected,
    Completed,
    Challenge
}

/// <summary>A challenge must be issued through the registered authentication scheme, never an arbitrary client URL.</summary>
public sealed record AccountLinkOutcome(
    AccountLinkOutcomeKind Kind,
    string? Message = null,
    AuthenticationProperties? ChallengeProperties = null,
    string? AuthenticationScheme = null);

/// <summary>One configured provider's global link and current mode activation, for account presentation.</summary>
public sealed record AccountLinkStatus(
    string ProviderId,
    string DisplayName,
    bool IsGloballyLinked,
    bool IsActiveForMode,
    string? ExternalDisplayName);
