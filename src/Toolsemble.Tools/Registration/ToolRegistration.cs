namespace Toolsemble.Tools;

/// <summary>
/// Separates public-facing Tool applications from headless Tool services, which
/// have no application slug or frontend integration contract.
/// </summary>
public enum ToolKind
{
    Application,
    Service
}

public enum ToolIntegrationType
{
    EmbeddedModule,
    ProxiedApplication
}

public enum ToolReleaseAudience
{
    Development = 0,
    Testing = 1,
    Public = 2
}

public static class ToolIntegrationContractVersions
{
    public const int EmbeddedModuleCurrent = 2;
}

public enum ToolHealthStatus
{
    NotConfigured,
    Healthy,
    Unhealthy
}

public sealed record ToolHealthResult(
    ToolHealthStatus Status,
    string Detail,
    int? StatusCode,
    long? DurationMilliseconds);

/// <summary>
/// Deployment-managed Tool registration. Key is the stable authorization and
/// delegation identity; Slug is optional public application routing metadata.
/// </summary>
public sealed class ToolRegistration
{
    public Guid Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public ToolKind Kind { get; set; } = ToolKind.Application;
    public string? Slug { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public ToolIntegrationType? IntegrationType { get; set; } = ToolIntegrationType.EmbeddedModule;
    public int? IntegrationContractVersion { get; set; } = ToolIntegrationContractVersions.EmbeddedModuleCurrent;
    public string? UpstreamBaseUrl { get; set; }
    public string? FrontendEntryPoint { get; set; }
    public string? HealthPath { get; set; }
    public List<string> Modes { get; set; } = [];
    public List<string> DelegationTargets { get; set; } = [];
    public ToolReleaseAudience ReleaseAudience { get; set; } = ToolReleaseAudience.Public;
    public bool AllowAnonymous { get; set; } = true;
    public bool Enabled { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

