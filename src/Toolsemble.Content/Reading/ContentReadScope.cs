namespace Toolsemble.Content;

/// <summary>
/// A host-resolved, trusted content read scope. The normal mode controls publication; an
/// authorized synthetic preview can inspect other modes within its selected source set.
/// This is not a browser-bound request DTO. The host must establish preview authority first.
/// </summary>
public sealed record ContentReadScope
{
    public string? ActiveModeId { get; init; }
    public bool IsSyntheticPreview { get; init; }
    public bool HasDeveloperInspection { get; init; }
    public bool HasSourceOverride { get; init; }
    public IReadOnlySet<string> EnabledSources { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Optional installation migration alias for detecting older visibility records.</summary>
    public string? LegacyStoredModeId { get; init; }

    /// <summary>Source composition compatibility; never grants publication visibility.</summary>
    public string? SourceModeId { get; init; }
    public bool UseGlobalSourcesWhenUnassigned { get; init; } = true;

    public bool CanInspectAcrossModes => IsSyntheticPreview && HasDeveloperInspection;
    public bool CanOverrideSources => CanInspectAcrossModes && HasSourceOverride;

    /// <summary>Outside a resolved request, no implicit source or mode may be selected.</summary>
    public static ContentReadScope NoRequest { get; } = new() { UseGlobalSourcesWhenUnassigned = false };
}

public interface IContentReadScopeAccessor
{
    ContentReadScope GetCurrent();
}
