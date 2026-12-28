using System.Security.Claims;
using Toolsemble.Content;
using Toolsemble.Content.Storage;
using Toolsemble.Core.Modes;
using Toolsemble.Identity;

namespace Toolsemble.Web.Hosting;

/// <summary>Normal-mode only content authority. No synthetic or central editor is enabled.</summary>
internal sealed class ContentEditorRequestAccess(IContentReadScopeAccessor scope,
    IReadOnlyList<SiteModeDefinition> modes, FrameworkRoleHierarchy roles) : IContentAuthoringRequestAccess
{
    public ContentReadScope GetScope() => scope.GetCurrent();
    public string? ModeDisplayName => modes.FirstOrDefault(mode => mode.Id == GetScope().ActiveModeId)?.DisplayName;
    public bool CanSelectModes(ClaimsPrincipal principal) => false;
    public bool CanEditItem(ClaimsPrincipal principal, ContentItem item) =>
        ContentEditorModePolicy.CanEditItem(item, GetScope().ActiveModeId, false,
            mode => roles.PrincipalHasScopedRole(principal, mode, FrameworkAccountRoles.Editor));
}
