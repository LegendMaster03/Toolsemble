using Toolsemble.Content;
using Toolsemble.Tools.Hosting;

namespace Toolsemble.Web.Hosting;

/// <summary>Public host scope, with no development inspection or source overrides.</summary>
internal sealed class ConfiguredContentScopeAccessor(
    IHttpContextAccessor accessor, IToolRequestModeResolver modes) : IContentReadScopeAccessor
{
    public ContentReadScope GetCurrent()
    {
        if (accessor.HttpContext is not { } request) return ContentReadScope.NoRequest;
        var mode = modes.ResolveMode(request);
        return new ContentReadScope { ActiveModeId = mode, UseGlobalSourcesWhenUnassigned = false };
    }
}
