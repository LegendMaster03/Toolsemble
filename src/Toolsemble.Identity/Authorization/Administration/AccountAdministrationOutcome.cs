namespace Toolsemble.Identity;

public enum AccountAdministrationOutcomeKind
{
    NotFound,
    InvalidRequest,
    Forbidden,
    Rejected,
    Completed
}

/// <summary>Host action required after a successful change to the acting account.</summary>
public enum AccountAdministrationSessionAction
{
    None,
    Refresh,
    RefreshAndReturnToProfile,
    ReturnToLogin
}

public sealed record AccountAdministrationOutcome(
    AccountAdministrationOutcomeKind Kind,
    string? Message = null,
    AccountAdministrationSessionAction SessionAction = AccountAdministrationSessionAction.None);
