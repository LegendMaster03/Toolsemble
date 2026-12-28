namespace Toolsemble.Tools;

/// <summary>
/// Persists stable Tool registration identities separately from public application slugs.
/// Implementations must enforce key immutability and case-insensitive key/slug uniqueness.
/// Registry operations do not authorize a request; the host access policy is a separate layer.
/// </summary>
public interface IToolRegistry
{
    Task<IReadOnlyList<ToolRegistration>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<ToolRegistration?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<ToolRegistration?> GetByKeyAsync(string key, CancellationToken cancellationToken = default);
    Task<ToolRegistration?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);
    Task SaveAsync(ToolRegistration registration, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
