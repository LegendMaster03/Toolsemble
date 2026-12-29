using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Toolsemble.Core.Modes.Connections;

namespace Toolsemble.Identity.AccountLinks;

/// <summary>
/// Coordinates external account linking against the host's existing Identity store.
/// The host supplies the authenticated account and authoritative request mode, and
/// retains its own concrete EF entities and routes. Provider login is global;
/// activation grants access to a single deployment-configured mode/resource.
/// </summary>
public sealed class AccountLinkWorkflow<TUser, TActivation, TContext>(
    UserManager<TUser> users,
    TContext db,
    IAccountLinkProviderCatalog providers,
    IModeExternalConnectionRegistry connections,
    AccountLinkWireNames names,
    ILogger<AccountLinkWorkflow<TUser, TActivation, TContext>> logger)
    where TUser : IdentityUser<Guid>, IFrameworkManagedAccount
    where TActivation : FrameworkAccountLinkModeActivation, new()
    where TContext : DbContext
{
    private DbSet<TActivation> Activations => db.Set<TActivation>();

    /// <summary>Enable an existing global link or create a fresh, single-use provider challenge.</summary>
    public async Task<AccountLinkOutcome> BeginAsync(
        TUser? user, string? activeModeId, string providerId, Func<string, string> callbackPath)
    {
        if (!IsActive(user)) return new(AccountLinkOutcomeKind.InvalidAccount);
        if (!TryGetConnection(activeModeId, providerId, out var provider, out var connection))
            return new(AccountLinkOutcomeKind.NotFound);

        var logins = await ProviderLoginsAsync(user!, provider.Descriptor.Id);
        if (logins.Count > 0)
        {
            var changed = await EnsureModeActivationAsync(user!.Id, connection!);
            return Completed(changed
                ? $"{provider.Descriptor.DisplayName} enabled for this site."
                : $"{provider.Descriptor.DisplayName} is already enabled for this site.");
        }

        var nonce = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var nonceResult = await users.SetAuthenticationTokenAsync(user!, names.LoginProvider,
            names.NonceName(provider.Descriptor.Id), nonce);
        if (!nonceResult.Succeeded)
            return Rejected("The account-link request could not be started.");

        var properties = provider.CreateChallengeProperties(user!.Id, nonce, callbackPath(provider.Descriptor.Id));
        properties.Items[names.ProviderId] = provider.Descriptor.Id;
        properties.Items[names.ModeId] = connection!.ModeId;
        return new(AccountLinkOutcomeKind.Challenge, ChallengeProperties: properties,
            AuthenticationScheme: provider.Descriptor.AuthenticationScheme);
    }

    /// <summary>
    /// Accept only a protected callback for the same authenticated user and current configured
    /// mode. Consume the nonce before changing link state, including when a later link operation fails.
    /// </summary>
    public async Task<AccountLinkOutcome> CompleteAsync(
        TUser? user, string? activeModeId, string providerId, HttpContext context)
    {
        if (!providers.TryGet(providerId, out var provider))
            return new(AccountLinkOutcomeKind.NotFound);

        try
        {
            if (!IsActive(user)) return new(AccountLinkOutcomeKind.InvalidAccount);
            var external = await provider.AuthenticateAsync(context);
            if (external is null || string.IsNullOrWhiteSpace(external.Identity.ProviderKey))
                return Rejected($"{provider.Descriptor.DisplayName} did not return a usable account identity.");

            if (!TryValidateCallback(user!.Id, activeModeId, provider, external.Properties,
                    out var connection, out var returnedNonce))
                return Rejected("The account-link response could not be verified.");

            var nonceName = names.NonceName(provider.Descriptor.Id);
            var pendingNonce = await users.GetAuthenticationTokenAsync(user, names.LoginProvider, nonceName);
            if (!SecureEquals(pendingNonce, returnedNonce))
                return Rejected("The account-link request is no longer valid.");

            // Identity persists token removal with a concurrency stamp. A competing
            // request that loses the optimistic update must not continue.
            var consumeResult = await users.RemoveAuthenticationTokenAsync(user, names.LoginProvider, nonceName);
            if (!consumeResult.Succeeded)
                return Rejected("The account-link request could not be completed.");

            var otherUser = await users.FindByLoginAsync(provider.Descriptor.Id, external.Identity.ProviderKey);
            if (otherUser is not null && otherUser.Id != user.Id)
                return Rejected($"That {provider.Descriptor.DisplayName} account is already connected to another account.");

            // The host's UserManager must use this same scoped context so the global
            // login and resource activation share an atomic relational transaction.
            await using var transaction = await db.Database.BeginTransactionAsync();
            var existing = await ProviderLoginsAsync(user, provider.Descriptor.Id);
            if (existing.Count > 0)
            {
                if (!existing.Any(login => string.Equals(login.ProviderKey, external.Identity.ProviderKey,
                        StringComparison.Ordinal)))
                    return Rejected($"{provider.Descriptor.DisplayName} is already linked to a different external account.");
            }
            else
            {
                var add = await users.AddLoginAsync(user, new UserLoginInfo(provider.Descriptor.Id,
                    external.Identity.ProviderKey, provider.Descriptor.DisplayName));
                if (!add.Succeeded) return Rejected(DescribeErrors(add));
            }

            if (!string.IsNullOrWhiteSpace(external.Identity.DisplayName))
            {
                var display = await users.SetAuthenticationTokenAsync(user, provider.Descriptor.Id,
                    names.ExternalDisplayName, external.Identity.DisplayName);
                if (!display.Succeeded)
                    logger.LogWarning("Linked provider {ProviderId} for user {UserId}, but could not persist its display name.",
                        provider.Descriptor.Id, user.Id);
            }

            await EnsureModeActivationAsync(user.Id, connection!);
            await transaction.CommitAsync();
            return Completed($"{provider.Descriptor.DisplayName} connected for this site.");
        }
        finally
        {
            await provider.CleanupAsync(context);
        }
    }

    /// <summary>Remove only this configured resource activation, preserving the global login.</summary>
    public async Task<AccountLinkOutcome> DisconnectAsync(TUser? user, string? activeModeId, string providerId)
    {
        if (!IsActive(user)) return new(AccountLinkOutcomeKind.InvalidAccount);
        if (!TryGetConnection(activeModeId, providerId, out var provider, out var connection))
            return new(AccountLinkOutcomeKind.NotFound);

        var activation = await Activations.FindAsync(user!.Id, connection!.ModeId, provider.Descriptor.Id);
        if (activation is null || !string.Equals(activation.ResourceId, connection.ResourceId, StringComparison.Ordinal))
            return Rejected($"{provider.Descriptor.DisplayName} is not enabled for this site.");

        Activations.Remove(activation);
        await db.SaveChangesAsync();
        return Completed($"{provider.Descriptor.DisplayName} disconnected from this site. The external account remains linked.");
    }

    /// <summary>Remove the global provider link and every activation of that provider across all modes.</summary>
    public async Task<AccountLinkOutcome> UnlinkAsync(TUser? user, string? activeModeId, string providerId)
    {
        if (!IsActive(user)) return new(AccountLinkOutcomeKind.InvalidAccount);
        if (!TryGetConnection(activeModeId, providerId, out var provider, out _))
            return new(AccountLinkOutcomeKind.NotFound);

        var logins = await ProviderLoginsAsync(user!, provider.Descriptor.Id);
        if (logins.Count == 0) return Rejected($"{provider.Descriptor.DisplayName} is not linked.");

        await using var transaction = await db.Database.BeginTransactionAsync();
        foreach (var login in logins)
        {
            var result = await users.RemoveLoginAsync(user!, login.LoginProvider, login.ProviderKey);
            if (!result.Succeeded) return Rejected(DescribeErrors(result));
        }

        // Token failures must not leave a usable partial link or outstanding callback.
        var displayRemoved = await users.RemoveAuthenticationTokenAsync(user!, provider.Descriptor.Id, names.ExternalDisplayName);
        if (!displayRemoved.Succeeded) return Rejected(DescribeErrors(displayRemoved));
        var nonceRemoved = await users.RemoveAuthenticationTokenAsync(user!, names.LoginProvider, names.NonceName(provider.Descriptor.Id));
        if (!nonceRemoved.Succeeded) return Rejected(DescribeErrors(nonceRemoved));

        var activations = await Activations.Where(a => a.UserId == user!.Id && a.ProviderId == provider.Descriptor.Id).ToListAsync();
        Activations.RemoveRange(activations);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return Completed($"{provider.Descriptor.DisplayName} unlinked from your account.");
    }

    /// <summary>Only providers explicitly configured for the resolved mode are visible in its account UI.</summary>
    public async Task<IReadOnlyList<AccountLinkStatus>> GetStatusAsync(TUser? user, string? activeModeId)
    {
        if (!IsActive(user) || string.IsNullOrWhiteSpace(activeModeId)) return [];
        var configured = connections.GetForMode(activeModeId).ToDictionary(c => c.ProviderId, StringComparer.OrdinalIgnoreCase);
        if (configured.Count == 0) return [];
        var linked = (await users.GetLoginsAsync(user!)).Select(l => l.LoginProvider).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var activations = (await Activations.Where(a => a.UserId == user!.Id && a.ModeId == activeModeId).ToListAsync())
            .ToDictionary(a => a.ProviderId, StringComparer.OrdinalIgnoreCase);
        var result = new List<AccountLinkStatus>();
        foreach (var provider in providers.All)
        {
            var descriptor = provider.Descriptor;
            if (!configured.TryGetValue(descriptor.Id, out var connection)) continue;
            var globallyLinked = linked.Contains(descriptor.Id);
            var active = globallyLinked && activations.TryGetValue(descriptor.Id, out var activation)
                && string.Equals(activation.ResourceId, connection.ResourceId, StringComparison.Ordinal);
            var display = globallyLinked
                ? await users.GetAuthenticationTokenAsync(user!, descriptor.Id, names.ExternalDisplayName)
                : null;
            result.Add(new(descriptor.Id, descriptor.DisplayName, globallyLinked, active, display));
        }
        return result;
    }

    private bool TryGetConnection(string? modeId, string providerId, out IAccountLinkProvider provider, out ModeExternalConnection? connection)
    {
        connection = null;
        return providers.TryGet(providerId, out provider!)
            && !string.IsNullOrWhiteSpace(modeId)
            && connections.TryGet(modeId, provider.Descriptor.Id, out connection);
    }

    private bool TryValidateCallback(Guid userId, string? currentModeId, IAccountLinkProvider provider,
        AuthenticationProperties properties, out ModeExternalConnection? connection, out string? nonce)
    {
        connection = null;
        nonce = null;
        return properties.Items.TryGetValue(names.ProviderId, out var protectedProvider)
            && string.Equals(protectedProvider, provider.Descriptor.Id, StringComparison.OrdinalIgnoreCase)
            && properties.Items.TryGetValue(names.UserId, out var protectedUser)
            && Guid.TryParse(protectedUser, out var parsedUser) && parsedUser == userId
            && properties.Items.TryGetValue(names.ModeId, out var protectedMode)
            && !string.IsNullOrWhiteSpace(protectedMode)
            && string.Equals(currentModeId, protectedMode, StringComparison.Ordinal)
            && connections.TryGet(protectedMode, provider.Descriptor.Id, out connection)
            && properties.Items.TryGetValue(names.Nonce, out nonce)
            && !string.IsNullOrWhiteSpace(nonce);
    }

    private async Task<IReadOnlyList<UserLoginInfo>> ProviderLoginsAsync(TUser user, string providerId) =>
        (await users.GetLoginsAsync(user)).Where(login =>
            string.Equals(login.LoginProvider, providerId, StringComparison.OrdinalIgnoreCase)).ToList();

    private async Task<bool> EnsureModeActivationAsync(Guid userId, ModeExternalConnection connection)
    {
        var activation = await Activations.FindAsync(userId, connection.ModeId, connection.ProviderId);
        if (activation is not null && string.Equals(activation.ResourceId, connection.ResourceId, StringComparison.Ordinal))
            return false;

        if (activation is null)
        {
            activation = new TActivation { UserId = userId, ModeId = connection.ModeId, ProviderId = connection.ProviderId };
            Activations.Add(activation);
        }
        activation.ResourceId = connection.ResourceId;
        activation.ActivatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        return true;
    }

    private static bool IsActive(TUser? user) => user is { DeletedAt: null, IsInteractiveAccount: true };

    private static bool SecureEquals(string? left, string? right)
    {
        if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right)) return false;
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return leftBytes.Length == rightBytes.Length && CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    private static string DescribeErrors(IdentityResult result) => string.Join(" ", result.Errors.Select(error => error.Description));
    private static AccountLinkOutcome Rejected(string message) => new(AccountLinkOutcomeKind.Rejected, message);
    private static AccountLinkOutcome Completed(string message) => new(AccountLinkOutcomeKind.Completed, message);
}
