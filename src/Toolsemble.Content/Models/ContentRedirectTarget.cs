namespace Toolsemble.Content;

/// <summary>Stable redirect candidate; callers must resolve it through the authorized content catalog before redirecting.</summary>
public sealed class ContentRedirectTarget
{
    public required string ContentKey { get; init; }
}
