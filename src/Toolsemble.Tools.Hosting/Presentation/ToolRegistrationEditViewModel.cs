using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Toolsemble.Tools.Hosting;

public sealed class ToolRegistrationEditViewModel
{
    public Guid? Id { get; set; }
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
    [BindNever]
    public List<ToolModeOptionViewModel> ModeOptions { get; set; } = [];
    [BindNever]
    public List<string> DelegationTargets { get; set; } = [];
    public string? DelegationTargetsText { get; set; }
    public ToolReleaseAudience ReleaseAudience { get; set; } = ToolReleaseAudience.Public;
    public bool AllowAnonymous { get; set; } = true;
    public bool Enabled { get; set; }
}

public sealed class ToolModeOptionViewModel
{
    public string Id { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
}

public sealed class DevelopmentToolListItemViewModel
{
    public required ToolRegistration Tool { get; init; }
    public required ToolHealthResult Health { get; init; }
    public IReadOnlyList<string> ModeLabels { get; init; } = [];
}
