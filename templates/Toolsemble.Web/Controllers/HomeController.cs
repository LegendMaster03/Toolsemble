using Microsoft.AspNetCore.Mvc;

namespace Toolsemble.Web.Controllers;

/// <summary>The empty project's default presentation; replace it with the installation's home page.</summary>
public sealed class HomeController : Controller
{
    [HttpGet("/")]
    public IActionResult Index() => View();
}
