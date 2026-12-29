using Microsoft.AspNetCore.Identity;
using Toolsemble.Identity;

namespace Toolsemble.Web.Identity;

public enum TemplateAccountKind { Human, Service }

/// <summary>Installation-owned account entity. Service identities may be defined later,
/// but never acquire ordinary password sign-in.</summary>
public sealed class TemplateAccount : IdentityUser<Guid>, IFrameworkManagedAccount
{
    public TemplateAccountKind AccountKind { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAt { get; set; }
    public bool IsInteractiveAccount => AccountKind == TemplateAccountKind.Human && DeletedAt is null;
}
