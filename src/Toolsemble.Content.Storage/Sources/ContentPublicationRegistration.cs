using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Toolsemble.Content.Storage;

/// <summary>
/// Registers content publication against explicit sources and a trusted host scope.
/// This does not register editor routes or create a default publishing privilege.
/// </summary>
public static class ContentPublicationRegistration
{
    public static IServiceCollection AddToolsembleContentPublication(
        this IServiceCollection services, IContentSourceRegistry sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        services.TryAddSingleton(sources);
        services.TryAddSingleton<ContentStorageCompatibility>(sources.Compatibility);
        services.TryAddSingleton<IContentStorageInitializer, ContentStorageInitializer>();
        services.TryAddScoped<IContentRepository, ScopedContentRepository>();
        services.TryAddScoped<ContentCatalogReader>();
        services.TryAddScoped<IContentRedirectService, ScopedContentRedirectService>();
        services.TryAddScoped<ContentPublicationService>();
        services.TryAddScoped<IContentAssetService>(provider =>
            new ScopedContentAssetService(provider.GetRequiredService<IContentSourceRegistry>(),
                provider.GetRequiredService<IContentReadScopeAccessor>(),
                provider.GetRequiredService<ContentCatalogReader>().GetForDetailAsync));
        services.TryAddSingleton<IContentBodyRenderer, ContentBodyRenderer>();
        return services;
    }
}
