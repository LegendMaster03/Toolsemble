namespace Toolsemble.Web.Identity;

/// <summary>Explicit opt-in configuration for public registration and email delivery.
/// Confirmation links use the configured HTTPS origin, not untrusted request host headers.</summary>
public sealed class AccountConfirmationOptions
{
    public bool AllowRegistration { get; set; }
    public string? PublicBaseUrl { get; set; }
    public string? SenderDomain { get; set; }
    public string DisplayName { get; set; } = "Toolsemble";

    public bool TryGetOrigin(out Uri? origin)
    {
        if (!Uri.TryCreate(PublicBaseUrl, UriKind.Absolute, out origin)
            || origin.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(origin.UserInfo)
            || origin.AbsolutePath != "/"
            || !string.IsNullOrEmpty(origin.Query) || !string.IsNullOrEmpty(origin.Fragment))
        {
            origin = null;
            return false;
        }
        return !string.IsNullOrWhiteSpace(SenderDomain);
    }
}
