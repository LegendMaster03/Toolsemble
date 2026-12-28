namespace Toolsemble.Tools;

public enum ToolAuthenticationStatus
{
    NoTicket,
    Authenticated,
    Rejected,
    HostUnavailable
}

/// <summary>
/// A verified host context is evidence of identity, not a grant to Tool-owned
/// resources. An unavailable host must never be treated as anonymous authority.
/// </summary>
public sealed record ToolAuthenticationResult<TContext>(
    ToolAuthenticationStatus Status,
    TContext? Context = null)
    where TContext : FrameworkToolAuthenticationContext;
