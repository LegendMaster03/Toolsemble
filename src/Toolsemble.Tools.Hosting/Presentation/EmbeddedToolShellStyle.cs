namespace Toolsemble.Tools.Hosting;

/// <summary>
/// Optional host-owned CSS classes for the shared embedded Tool shell.
/// These change presentation only, not Tool registration, routing, or access.
/// </summary>
public sealed record EmbeddedToolShellStyle(
    string? StatusClass = null,
    string? HeadingClass = null,
    string? DescriptionClass = null,
    string? MessageClass = null,
    string? FailureClass = null,
    string? FailureHeadingClass = null);
