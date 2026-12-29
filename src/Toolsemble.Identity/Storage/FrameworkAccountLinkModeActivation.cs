namespace Toolsemble.Identity;

/// <summary>
/// Records activation of an external provider resource for one normal
/// site mode, without duplicating the globally linked account identity.
/// </summary>
public abstract class FrameworkAccountLinkModeActivation
{
    public const int ModeIdMaxLength = 100;
    public const int ProviderIdMaxLength = 100;
    public const int ResourceIdMaxLength = 256;

    public Guid UserId { get; set; }
    public string ModeId { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    public string ResourceId { get; set; } = string.Empty;
    public DateTimeOffset ActivatedAt { get; set; } = DateTimeOffset.UtcNow;
}
