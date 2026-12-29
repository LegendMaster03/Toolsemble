using System.Security.Claims;

namespace Toolsemble.Content.Storage;

/// <summary>Host-owned authority and mode metadata for a protected editor route.
/// Implementations must use trusted request resolution and authenticated claims;
/// browser form values never choose edit authority or source scope.</summary>
public interface IContentAuthoringRequestAccess
{
    ContentReadScope GetScope();
    string? ModeDisplayName { get; }
    bool CanEditItem(ClaimsPrincipal principal, ContentItem item);
    bool CanSelectModes(ClaimsPrincipal principal);
}
