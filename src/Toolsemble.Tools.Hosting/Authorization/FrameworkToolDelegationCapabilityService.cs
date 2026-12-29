using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Toolsemble.Tools.Hosting;

/// <summary>
/// Issues short-lived, server-only delegation capabilities scoped to a source
/// Tool's authenticated registration key. Uses are bounded and independently
/// validated; browser-facing Tool tickets are not delegation capabilities.
/// </summary>
public class FrameworkToolDelegationCapabilityService<TContext> : IToolDelegationCapabilities<TContext> where TContext : class, IToolRegistrationContext
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
    public const int MaximumUses = 32;

    private readonly ConcurrentDictionary<string, CapabilityEntry> _capabilities =
        new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;
    private readonly string _tokenPrefix;

    public FrameworkToolDelegationCapabilityService(TimeProvider? timeProvider = null, string tokenPrefix = "toolsemble_td_v1_")
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenPrefix);
        _tokenPrefix = tokenPrefix;
    }

    /// <summary>Issues a capability only to the registration already identified by the authoritative context.</summary>
    public string Issue(
        string sourceToolKey,
        TContext authenticationContext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceToolKey);
        ArgumentNullException.ThrowIfNull(authenticationContext);

        if (!string.Equals(
                sourceToolKey,
                authenticationContext.RegistrationKey,
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "The source Tool key must match the authoritative authentication context.",
                nameof(sourceToolKey));
        }

        var now = _timeProvider.GetUtcNow();
        RemoveExpired(now);

        while (true)
        {
            var capability = $"{_tokenPrefix}{Convert.ToHexString(RandomNumberGenerator.GetBytes(32))}";
            if (_capabilities.TryAdd(
                    capability,
                    new CapabilityEntry(
                        sourceToolKey,
                        authenticationContext,
                        now.Add(Lifetime))))
            {
                return capability;
            }
        }
    }

    /// <summary>Validates source scope and expiry, then atomically accounts for a bounded use.</summary>
    public bool TryUse(
        string sourceToolKey,
        string capability,
        out TContext? authenticationContext)
    {
        authenticationContext = null;
        if (string.IsNullOrWhiteSpace(sourceToolKey)
            || string.IsNullOrWhiteSpace(capability)
            || !_capabilities.TryGetValue(capability, out var entry))
        {
            return false;
        }

        var now = _timeProvider.GetUtcNow();
        if (entry.ExpiresAt <= now)
        {
            _capabilities.TryRemove(capability, out _);
            return false;
        }

        if (!string.Equals(entry.SourceToolKey, sourceToolKey, StringComparison.Ordinal))
        {
            return false;
        }

        if (Interlocked.Increment(ref entry.UseCount) > MaximumUses)
        {
            _capabilities.TryRemove(capability, out _);
            return false;
        }

        authenticationContext = entry.AuthenticationContext;
        return true;
    }

    private void RemoveExpired(DateTimeOffset now)
    {
        foreach (var entry in _capabilities)
        {
            if (entry.Value.ExpiresAt <= now)
            {
                _capabilities.TryRemove(entry.Key, out _);
            }
        }
    }

    private sealed class CapabilityEntry(
        string sourceToolKey,
        TContext authenticationContext,
        DateTimeOffset expiresAt)
    {
        public string SourceToolKey { get; } = sourceToolKey;
        public TContext AuthenticationContext { get; } = authenticationContext;
        public DateTimeOffset ExpiresAt { get; } = expiresAt;
        public int UseCount;
    }
}
