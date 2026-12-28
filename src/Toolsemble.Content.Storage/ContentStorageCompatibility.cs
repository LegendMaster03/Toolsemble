using Microsoft.EntityFrameworkCore;

namespace Toolsemble.Content.Storage;

/// <summary>
/// Optional installation migration policy. The portable default preserves stable IDs and does not
/// mutate registration data. An existing deployment can normalize its historic mode aliases and
/// migrate its own known Tool registrations without teaching the storage library their identities.
/// </summary>
public class ContentStorageCompatibility
{
    public static ContentStorageCompatibility None { get; } = new();

    public virtual string? GetLegacyModeName(string modeId) => null;

    public virtual string NormalizeStoredModeId(long revisionId, string storedValue)
    {
        if (string.IsNullOrWhiteSpace(storedValue))
            throw new InvalidOperationException($"Revision {revisionId} contains an empty site mode.");
        return storedValue.Trim();
    }

    public virtual Task ApplyToolRegistrationMigrationsAsync(
        ContentDbContext context, bool addedDelegationTargets, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
