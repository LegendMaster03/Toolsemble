namespace Toolsemble.Content.Storage;

/// <summary>Source composition is evaluated before content publication checks.</summary>
public static class ContentReadSourceSelection
{
    public static IReadOnlyList<ContentSourceDefinition> SelectForScope(
        this IContentSourceRegistry registry, ContentReadScope scope)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(scope);

        if (scope.CanOverrideSources)
            return registry.GetSourcesByKeys(scope.EnabledSources);

        if (scope.ActiveModeId is { Length: > 0 } activeModeId)
            return registry.GetDefaultSources(activeModeId);

        if (scope.IsSyntheticPreview)
            return [];

        if (scope.SourceModeId is { Length: > 0 } sourceModeId)
            return registry.GetDefaultSources(sourceModeId);

        return scope.UseGlobalSourcesWhenUnassigned ? registry.GetGlobalSources() : [];
    }
}
