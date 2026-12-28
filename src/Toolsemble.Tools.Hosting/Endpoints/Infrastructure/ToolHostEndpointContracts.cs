using System.Security.Claims;

namespace Toolsemble.Tools.Hosting;

/// <summary>Resolves the normal mode from trusted request routing, never from a caller-supplied Tool parameter.</summary>
public interface IToolRequestModeResolver
{
    string? ResolveMode(HttpContext context);
}

public interface IFrameworkToolAuthenticationContextProvider
{
    Task<FrameworkToolAuthenticationContext?> CreateAsync(ToolRegistration tool, ClaimsPrincipal principal,
        string mode, CancellationToken cancellationToken = default);
    Task<FrameworkToolAuthenticationContext?> CreateDelegatedAsync(ToolRegistration target,
        FrameworkToolAuthenticationContext source, CancellationToken cancellationToken = default);
    Task<FrameworkToolAuthenticationContext?> CreatePrivateTunnelAsync(ToolRegistration target,
        FrameworkToolAuthenticationContext source, CancellationToken cancellationToken = default);
}

public sealed class DefaultToolAuthenticationContextProvider(FrameworkToolAuthenticationContextFactory factory)
    : IFrameworkToolAuthenticationContextProvider
{
    public Task<FrameworkToolAuthenticationContext?> CreateAsync(ToolRegistration tool, ClaimsPrincipal principal,
        string mode, CancellationToken cancellationToken = default) => Task.FromResult(factory.Create(tool, principal, mode));
    public Task<FrameworkToolAuthenticationContext?> CreateDelegatedAsync(ToolRegistration target,
        FrameworkToolAuthenticationContext source, CancellationToken cancellationToken = default) =>
        factory.CreateTargetScopedAsync(target, source, true, cancellationToken);
    public Task<FrameworkToolAuthenticationContext?> CreatePrivateTunnelAsync(ToolRegistration target,
        FrameworkToolAuthenticationContext source, CancellationToken cancellationToken = default) =>
        factory.CreateTargetScopedAsync(target, source, false, cancellationToken);
}

public interface IToolTicketService<TContext> where TContext : class, IToolRegistrationContext
{
    string Issue(TContext context);
    bool TryRedeem(string registrationKey, string ticket, out TContext? context);
}

public interface IToolDelegationCapabilities<TContext> where TContext : class, IToolRegistrationContext
{
    string Issue(string sourceToolKey, TContext context);
    bool TryUse(string sourceToolKey, string capability, out TContext? context);
}
