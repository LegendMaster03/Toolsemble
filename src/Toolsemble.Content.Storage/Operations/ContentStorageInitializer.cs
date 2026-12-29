using Microsoft.EntityFrameworkCore;

namespace Toolsemble.Content.Storage;

public interface IContentStorageInitializer
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Initializes the shared content schema for every configured source before
/// use. It does not migrate an installation’s separately owned domain schema.
/// </summary>
public sealed class ContentStorageInitializer : IContentStorageInitializer
{
    private readonly IContentSourceRegistry _sourceRegistry;

    public ContentStorageInitializer(IContentSourceRegistry sourceRegistry)
    {
        _sourceRegistry = sourceRegistry;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        foreach (var source in _sourceRegistry.GetAllSources())
        {
            await using var context = _sourceRegistry.CreateContext(source.Key);
            await ContentStorageSchema.EnsureCurrentAsync(context, cancellationToken);
        }
    }
}
