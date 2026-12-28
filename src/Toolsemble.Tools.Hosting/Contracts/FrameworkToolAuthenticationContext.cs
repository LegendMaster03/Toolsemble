using System.Text.Json.Serialization;

namespace Toolsemble.Tools.Hosting;

public sealed class ToolHostApiSession
{
    public int ContractVersion { get; init; } = 1;
    public string ToolKey { get; init; } = string.Empty;
    public required string ToolSlug { get; init; }
    public required string SiteMode { get; init; }
    public required ToolHostUserContext User { get; init; }
    public IReadOnlyList<string> GlobalRoles { get; init; } = [];
}

public class FrameworkToolAuthenticationContext : IToolRegistrationContext
{
    public int ContractVersion { get; init; } = 1;
    public string ToolKey { get; init; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolSlug { get; init; }

    /// <summary>
    /// Immediate ordinary Tool-to-Tool delegation source for target-scoped contexts. These fields
    /// are omitted for normal browser-to-Tool and private-tunnel contexts.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DelegatedFromToolKey { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DelegatedFromToolSlug { get; init; }

    /// <summary>
    /// Immediate source Tool for a target-scoped private-tunnel context. Site emits these fields
    /// only after the configured private source-to-target relationship has been authorized. They
    /// are distinct from ordinary Tool delegation provenance.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PrivateTunnelSourceToolKey { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PrivateTunnelSourceToolSlug { get; init; }

    public required string SiteMode { get; init; }
    public required ToolHostUserContext User { get; init; }
    public IReadOnlyList<string> GlobalRoles { get; init; } = [];

    /// <summary>
    /// Effective account roles scoped to SiteMode. This additive contract-v1 field is always
    /// emitted by current Site versions; older Site versions omit it.
    /// </summary>
    public IReadOnlyList<string> ScopedRoles { get; init; } = [];

    [JsonIgnore]
    public string RegistrationKey =>
        !string.IsNullOrWhiteSpace(ToolKey)
            ? ToolKey
            : ToolSlug ?? string.Empty;
}

public sealed class ToolPrivateTunnelTicketResponse
{
    public required string TargetKey { get; init; }
    public required string Ticket { get; init; }
    public required string IntrospectionPath { get; init; }
}
