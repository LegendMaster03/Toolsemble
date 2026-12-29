using Toolsemble.Content;

namespace Toolsemble.Tests;

public sealed class ContentEditorModePolicyTests
{
    [Fact]
    public void SharedPageRequiresAuthorityForEveryAssignedMode()
    {
        var item = new ContentItem { VisibleInModes = ["museum", "library"] };
        Assert.False(ContentEditorModePolicy.CanEditItem(item, "museum", false, mode => mode == "museum"));
        Assert.True(ContentEditorModePolicy.CanEditItem(item, "museum", false, _ => true));
        Assert.False(ContentEditorModePolicy.CanEditItem(item, "unrelated", false, _ => true));
        Assert.False(ContentEditorModePolicy.CanEditItem(item, null, false, _ => true));
        Assert.True(ContentEditorModePolicy.CanEditItem(item, null, true, _ => true));
        Assert.False(ContentEditorModePolicy.CanEditItem(item, null, true, mode => mode == "museum"));
    }

    [Fact]
    public void PostedModeAssignmentsAreReplacedByTrustedCreationOrExistingAssignments()
    {
        var submitted = new ContentAuthoringDocument { VisibleModesSelection = ["unrelated"], VisibleModesText = "unrelated" };
        ContentEditorModePolicy.ForceNewDocumentMode(submitted, "museum");
        Assert.Equal(["museum"], submitted.VisibleModesSelection);
        Assert.Equal("museum", submitted.VisibleModesText);

        var current = new ContentAuthoringDocument { VisibleModesSelection = ["museum", "library"], VisibleModesText = "museum, library" };
        ContentEditorModePolicy.PreserveExistingDocumentModes(submitted, current);
        Assert.Equal(current.VisibleModesSelection, submitted.VisibleModesSelection);
        Assert.Equal(current.VisibleModesText, submitted.VisibleModesText);
        submitted.VisibleModesSelection.Clear();
        Assert.Equal(2, current.VisibleModesSelection.Count);
    }
}
