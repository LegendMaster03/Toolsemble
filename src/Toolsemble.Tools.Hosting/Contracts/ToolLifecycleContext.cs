using System.Text.Json.Serialization;

namespace Toolsemble.Tools.Hosting;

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
