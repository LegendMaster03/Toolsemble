using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Toolsemble.Content.Storage;

/// <summary>
/// Shared upload, replacement and preview workflow. The normal editor uses only
/// the installation's authoring source; a separately protected central route may
/// explicitly choose another configured source. No public routes are declared here.
/// </summary>
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public abstract class ContentMediaLibraryControllerBase(
    IContentAssetService assets, IContentSourceRegistry sources) : Controller
{
    protected abstract bool IsCentralAuthoring { get; }
    protected string RouteBase => IsCentralAuthoring ? "/development/media" : "/editor/media";

    [HttpGet("")]
    public async Task<IActionResult> Index(string? source, CancellationToken cancellationToken)
    {
        try
        {
            var selected = ResolveSource(source);
            var items = (await assets.GetForSourceAsync(selected, cancellationToken)).ToList();
            await ContentAssetUsage.PopulateAsync(sources, items, cancellationToken);
            return View("~/Views/ContentMediaLibrary/Index.cshtml", new ContentAssetLibraryViewModel
            {
                SourceKey = selected,
                Sources = IsCentralAuthoring ? ContentEditorSourcePolicy.GetCentralSources(sources)
                    .Select(item => new ContentAuthoringSourceOption { Key = item.Key, DisplayName = item.DisplayName }).ToList() : [],
                Assets = items,
                RouteBase = RouteBase,
                IsCentralAuthoring = IsCentralAuthoring
            });
        }
        catch (InvalidOperationException) { return BadRequest(); }
    }

    [HttpPost("upload")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Upload(string? source, IFormFile? file, CancellationToken cancellationToken)
    {
        try
        {
            var selected = ResolveSource(source);
            if (file is null)
                TempData["ContentMediaError"] = "Choose an image or PDF to upload.";
            else
            {
                await using var stream = file.OpenReadStream();
                var asset = await assets.UploadAsync(selected, file.FileName, file.ContentType, stream, file.Length, cancellationToken);
                TempData["ContentMediaSuccess"] = IsCentralAuthoring
                    ? $"Stored '{asset.FileName}' in {selected}." : $"Stored '{asset.FileName}'.";
            }
            return RedirectLibrary(selected);
        }
        catch (InvalidOperationException ex)
        {
            TempData["ContentMediaError"] = ex.Message;
            return RedirectToAction(nameof(Index));
        }
    }

    [HttpPost("{assetKey}/replace")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Replace(string assetKey, string? source, IFormFile? file, CancellationToken cancellationToken)
    {
        try
        {
            var selected = ResolveSource(source);
            if (file is null)
                TempData["ContentMediaError"] = "Choose a replacement file.";
            else
            {
                await using var stream = file.OpenReadStream();
                var asset = await ContentAssetReplacement.ReplaceAsync(assets, sources, selected, assetKey,
                    file.FileName, file.ContentType, stream, file.Length, cancellationToken);
                TempData["ContentMediaSuccess"] = IsCentralAuthoring
                    ? $"Replaced '{asset.FileName}' in {selected} without changing its stable media URL."
                    : $"Replaced '{asset.FileName}' without changing its stable media URL.";
            }
            return RedirectLibrary(selected);
        }
        catch (InvalidOperationException ex)
        {
            TempData["ContentMediaError"] = ex.Message;
            return RedirectToAction(nameof(Index));
        }
    }

    [HttpGet("{assetKey}/preview")]
    public async Task<IActionResult> Preview(string assetKey, string? source, CancellationToken cancellationToken)
    {
        try
        {
            var asset = await assets.GetFromSourceAsync(ResolveSource(source), assetKey, cancellationToken);
            if (asset is null) return NotFound();
            Response.Headers.XContentTypeOptions = "nosniff";
            if (asset.MediaType == "image/svg+xml")
                Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
            return File(asset.Data, asset.MediaType);
        }
        catch (InvalidOperationException) { return NotFound(); }
    }

    private string ResolveSource(string? requested) => IsCentralAuthoring
        ? ContentEditorSourcePolicy.ResolveCentralSourceKey(sources, requested)
        : sources.AuthoringSourceKey;

    private IActionResult RedirectLibrary(string source) => IsCentralAuthoring
        ? Redirect($"{RouteBase}?source={Uri.EscapeDataString(source)}")
        : RedirectToAction(nameof(Index));
}
