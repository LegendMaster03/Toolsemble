using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Toolsemble.Content;
using Toolsemble.Content.Storage;

namespace Toolsemble.Web.Controllers;

/// <summary>Site-scoped editor. The host's ModeEditor policy decides whether an account may enter.</summary>
[Authorize(Policy = "ModeEditor")]
[Route("editor/content")]
[RequestSizeLimit(ContentInputPolicy.MaxAuthoringRequestBytes)]
public sealed class ContentAuthoringController(IContentAuthoringService authoring,
    IContentBodyRenderer renderer, IContentPageComposer composer, IContentSourceRegistry sources,
    IContentAuthoringRequestAccess access) : ContentAuthoringControllerBase(authoring, renderer, composer, sources, access)
{
    protected override bool IsCentralAuthoring => false;
}
