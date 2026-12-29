namespace Toolsemble.Identity;

/// <summary>Mutable account properties used by shared human-account registration
/// and sign-in. The installation owns concrete persistence and account deletion policy.</summary>
public interface IFrameworkManagedAccount : IFrameworkAccount
{
    new string DisplayName { get; set; }
    DateTimeOffset CreatedAt { get; set; }
    DateTimeOffset? DeletedAt { get; set; }
}

public static class FrameworkAccountLimits
{
    public const int DisplayNameMaxLength = 80;
}
