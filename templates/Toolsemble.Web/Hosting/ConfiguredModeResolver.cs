using Toolsemble.Core.Hosting;
using Toolsemble.Core.Modes;
using Toolsemble.Tools.Hosting;

namespace Toolsemble.Web.Hosting;

/// <summary>
/// Maps the actual request host to an explicitly registered normal mode.
/// Neither query values nor cookies can select a mode or enable preview privileges.
/// </summary>
internal sealed class ConfiguredModeResolver(
    ModeHostingOptions hosting, IReadOnlyList<SiteModeDefinition> registeredModes) : IToolRequestModeResolver
{
    public string? ResolveMode(HttpContext context)
    {
        var id = hosting.ResolveModeId(context.Request.Host.Host);
        return registeredModes.FirstOrDefault(mode => mode.Id == id)?.Id;
    }
}
