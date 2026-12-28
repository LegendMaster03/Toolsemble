using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Toolsemble.Tools.Hosting;

public interface IToolRegistrationContext
{
    string RegistrationKey { get; }
}

/// <summary>Process-local, single-use, registration-scoped capabilities. Hosts use separate
/// stores for each capability class; multi-instance deployments require shared atomic storage.</summary>
public sealed class ToolTicketStore<TContext> : IToolTicketService<TContext> where TContext : class, IToolRegistrationContext
{
    private readonly TimeProvider _clock;
    private readonly TimeSpan _lifetime;
    private readonly ConcurrentDictionary<string, Entry> _tickets = new(StringComparer.Ordinal);

    public ToolTicketStore(TimeProvider? clock = null, TimeSpan? lifetime = null)
    {
        _clock = clock ?? TimeProvider.System;
        _lifetime = lifetime ?? TimeSpan.FromSeconds(30);
        if (_lifetime <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(lifetime));
    }

    /// <summary>Creates a fresh opaque token scoped to this store and the context's stable Tool key.</summary>
    public string Issue(TContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(context.RegistrationKey);
        var now = _clock.GetUtcNow();
        foreach (var entry in _tickets)
            if (entry.Value.ExpiresAt <= now) _tickets.TryRemove(entry.Key, out _);

        while (true)
        {
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            if (_tickets.TryAdd(token, new Entry(context, now.Add(_lifetime)))) return token;
        }
    }

    /// <summary>Atomically consumes a token, rejecting expiry, replay and a mismatched registration.</summary>
    public bool TryRedeem(string registrationKey, string ticket, out TContext? context)
    {
        context = null;
        if (string.IsNullOrWhiteSpace(registrationKey) || string.IsNullOrWhiteSpace(ticket))
            return false;

        // Consume even a wrong-target redemption attempt, matching the established one-use policy.
        if (!_tickets.TryRemove(ticket, out var entry)
            || entry.ExpiresAt <= _clock.GetUtcNow()
            || !string.Equals(entry.Context.RegistrationKey, registrationKey, StringComparison.Ordinal))
            return false;
        context = entry.Context;
        return true;
    }

    private sealed record Entry(TContext Context, DateTimeOffset ExpiresAt);
}
