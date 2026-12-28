using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Toolsemble.Content;
using Toolsemble.Content.Storage;

namespace Toolsemble.Web.Controllers;

/// <summary>Protected normal-mode media workspace using the configured authoring source.</summary>
[Authorize(Policy = "ModeEditor")]
[Route("editor/media")]
[RequestSizeLimit(ContentInputPolicy.MaxAssetUploadBytes + 65_536)]
public sealed class ContentMediaLibraryController(IContentAssetService assets, IContentSourceRegistry sources)
    : ContentMediaLibraryControllerBase(assets, sources)
{
    protected override bool IsCentralAuthoring => false;
}
