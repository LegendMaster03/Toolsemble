using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Toolsemble.Content;
using Toolsemble.Content.Storage;

namespace Toolsemble.Web.Controllers;

/// <summary>Media dependencies on authorized pages within the normal editor scope.</summary>
[Authorize(Policy = "ModeEditor")]
[Route("editor/content/{slug}/media")]
[RequestSizeLimit(ContentInputPolicy.MaxAssetUploadBytes + 65_536)]
public sealed class ContentMediaAuthoringController(IContentAssetService assets, IContentSourceRegistry sources,
    IContentAuthoringService authoring, IContentAuthoringRequestAccess access)
    : ContentMediaAuthoringControllerBase(assets, sources, authoring, access)
{
    protected override bool IsCentralAuthoring => false;
}
