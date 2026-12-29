global using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Authentication;

namespace Toolsemble.Identity.AccountLinks;

public enum AccountLinkProtocol
{
    OAuth,
    OpenIddict
}

public sealed record AccountLinkProviderDescriptor(
    string Id,
    string DisplayName,
    string AuthenticationScheme,
    AccountLinkProtocol Protocol);

public sealed record AccountLinkIdentity(
    string ProviderKey,
    string? DisplayName);

public sealed record AccountLinkAuthenticationResult(
    AccountLinkIdentity Identity,
    AuthenticationProperties Properties);

/// <summary>
/// Protocol adapter for linking an external identity to an existing global
/// account. The challenge carries the account ID and one-time nonce;
/// persistence and mode-specific activation are separate responsibilities.
/// </summary>
public interface IAccountLinkProvider
{
    AccountLinkProviderDescriptor Descriptor { get; }

    AuthenticationProperties CreateChallengeProperties(
        Guid userId,
        string nonce,
        string callbackPath);

    Task<AccountLinkAuthenticationResult?> AuthenticateAsync(HttpContext context);

    Task CleanupAsync(HttpContext context);
}

/// <summary>Validated installed account-link providers, addressed by their stable case-insensitive identifiers.</summary>
public interface IAccountLinkProviderCatalog
{
    IReadOnlyList<IAccountLinkProvider> All { get; }

    bool TryGet(string providerId, out IAccountLinkProvider provider);
}

/// <summary>Rejects malformed and duplicate provider registrations before the first link challenge.</summary>
public sealed class AccountLinkProviderCatalog : IAccountLinkProviderCatalog
{
    private readonly IReadOnlyDictionary<string, IAccountLinkProvider> _byId;

    public AccountLinkProviderCatalog(IEnumerable<IAccountLinkProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);

        var all = providers.ToList();
        var byId = new Dictionary<string, IAccountLinkProvider>(StringComparer.OrdinalIgnoreCase);

        foreach (var provider in all)
        {
            ArgumentNullException.ThrowIfNull(provider);
            var descriptor = provider.Descriptor
                ?? throw new InvalidOperationException("An account-link provider returned no descriptor.");

            ValidateDescriptor(descriptor);

            if (!byId.TryAdd(descriptor.Id, provider))
            {
                throw new InvalidOperationException(
                    $"Duplicate account-link provider ID '{descriptor.Id}'.");
            }
        }

        All = all.AsReadOnly();
        _byId = byId;
    }

    public IReadOnlyList<IAccountLinkProvider> All { get; }

    public bool TryGet(string providerId, out IAccountLinkProvider provider) =>
        _byId.TryGetValue(providerId, out provider!);

    private static void ValidateDescriptor(AccountLinkProviderDescriptor descriptor)
    {
        if (string.IsNullOrWhiteSpace(descriptor.Id))
        {
            throw new InvalidOperationException("Account-link provider IDs can not be blank.");
        }

        if (!string.Equals(descriptor.Id, descriptor.Id.ToLowerInvariant(), StringComparison.Ordinal)
            || descriptor.Id.Any(character =>
                !(character is >= 'a' and <= 'z'
                    or >= '0' and <= '9'
                    or '-'))
            || descriptor.Id[0] == '-'
            || descriptor.Id[^1] == '-')
        {
            throw new InvalidOperationException(
                $"Account-link provider ID '{descriptor.Id}' must use lowercase letters, numbers, and internal hyphens only.");
        }

        if (string.IsNullOrWhiteSpace(descriptor.DisplayName))
        {
            throw new InvalidOperationException(
                $"Account-link provider '{descriptor.Id}' has no display name.");
        }

        if (string.IsNullOrWhiteSpace(descriptor.AuthenticationScheme))
        {
            throw new InvalidOperationException(
                $"Account-link provider '{descriptor.Id}' has no authentication scheme.");
        }
    }
}

/// <summary>
/// Names persisted in authentication properties and Identity tokens. An existing
/// installation must keep its original names when adopting the library.
/// </summary>
public sealed record AccountLinkWireNames(
    string ProviderId,
    string UserId,
    string ModeId,
    string Nonce,
    string LoginProvider,
    string ExternalDisplayName = "external-display-name")
{
    public static AccountLinkWireNames Default { get; } = new(
        "toolsemble.account-link.provider",
        "toolsemble.account-link.user",
        "toolsemble.account-link.mode",
        "toolsemble.account-link.nonce",
        "Toolsemble.AccountLinks");

    public string NonceName(string providerId) => $"nonce:{providerId}";
}
