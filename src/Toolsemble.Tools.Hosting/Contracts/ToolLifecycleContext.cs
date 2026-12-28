using System.Text.Json.Serialization;

namespace Toolsemble.Tools.Hosting;

/// <summary>
/// Server-only lifecycle event context. Stable registration keys are authoritative;
/// legacy application slugs remain a compatibility fallback for version-one consumers.
/// </summary>
public sealed record ToolLifecycleContext(
    int ContractVersion,
    string? ToolSlug,
    Guid EventId,
    string EventType,
    Guid SubjectId,
    DateTimeOffset OccurredAt) : IToolRegistrationContext
{
    public string ToolKey { get; init; } = ToolSlug ?? string.Empty;

    [JsonIgnore]
    public string RegistrationKey =>
        !string.IsNullOrWhiteSpace(ToolKey)
            ? ToolKey
            : ToolSlug ?? string.Empty;
}
