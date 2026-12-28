using Microsoft.AspNetCore.Mvc;

namespace Toolsemble.Tool.Controllers;

/// <summary>The standalone entry point; application-specific routes and services belong in this project.</summary>
public sealed class ToolController : Controller
{
    [HttpGet("/")]
    public IActionResult Index() => View();
}
