namespace Toolsemble.Content;

/// <summary>
/// Mode-scoped authoring is stricter than publication: an editor must have authority
/// for every mode affected by a shared page. A central mode-selection grant must be
/// established by the host before this policy is invoked.
/// </summary>
public static class ContentEditorModePolicy
{
    public static bool CanEditItem(ContentItem item, string? activeModeId, bool canSelectModes,
        Func<string, bool> canEditMode)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(canEditMode);
        if (!canSelectModes && (string.IsNullOrWhiteSpace(activeModeId)
            || !item.VisibleInModes.Contains(activeModeId, StringComparer.OrdinalIgnoreCase)))
            return false;

        return item.VisibleInModes.All(canEditMode);
    }

    /// <summary>Mode-scoped creation assigns only the host-resolved normal mode.</summary>
    public static void ForceNewDocumentMode(ContentAuthoringDocument document, string activeModeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(activeModeId);
        document.VisibleModesSelection = [activeModeId];
        document.VisibleModesText = activeModeId;
    }

    /// <summary>Preserves authoritative assignments instead of trusting posted mode IDs.</summary>
    public static void PreserveExistingDocumentModes(ContentAuthoringDocument submitted, ContentAuthoringDocument current)
    {
        submitted.VisibleModesSelection = current.VisibleModesSelection.ToList();
        submitted.VisibleModesText = current.VisibleModesText;
    }
}
