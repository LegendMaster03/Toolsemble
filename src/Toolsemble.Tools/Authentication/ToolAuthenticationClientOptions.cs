namespace Toolsemble.Tools;

/// <summary>
/// Installation-owned server configuration. The authority is fixed at startup,
/// not read from browser headers, the forwarded request, or the ticket.
/// </summary>
public sealed record ToolAuthenticationClientOptions(
    Uri HostOrigin,
    string RegistrationKey,
    string? PublicSlug = null,
    string HeaderPrefix = "X-Toolsemble-Tool-",
    int MaximumResponseBytes = 1024 * 1024,
    int TimeoutSeconds = 5)
{
    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(HostOrigin);
        if (!HostOrigin.IsAbsoluteUri || HostOrigin.Scheme is not ("http" or "https")
            || !string.IsNullOrEmpty(HostOrigin.UserInfo)
            || HostOrigin.AbsolutePath != "/"
            || !string.IsNullOrEmpty(HostOrigin.Query)
            || !string.IsNullOrEmpty(HostOrigin.Fragment))
            throw new ArgumentException("The Tool Host origin must be an absolute HTTP(S) authority without a path, credentials, query or fragment.", nameof(HostOrigin));

        if (!ToolRegistrationIdentity.IsValidSegment(RegistrationKey))
            throw new ArgumentException("A valid stable Tool registration key is required.", nameof(RegistrationKey));
        if (PublicSlug is not null && !ToolRegistrationIdentity.IsValidSegment(PublicSlug))
            throw new ArgumentException("The optional public Tool slug is invalid.", nameof(PublicSlug));
        if (MaximumResponseBytes < 1)
            throw new ArgumentOutOfRangeException(nameof(MaximumResponseBytes));
        if (TimeoutSeconds < 1)
            throw new ArgumentOutOfRangeException(nameof(TimeoutSeconds));

        _ = new ToolWireHeaders(HeaderPrefix);
    }

    internal bool MatchesIntrospectionPath(string path) =>
        string.Equals(path, $"/tool-host/registrations/{RegistrationKey}/api/introspect", StringComparison.Ordinal)
        || (PublicSlug is not null
            && string.Equals(path, $"/tool-host/{PublicSlug}/api/introspect", StringComparison.Ordinal));
}
