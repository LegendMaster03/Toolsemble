namespace Toolsemble.Tools;

public interface IToolRegistry
{
    Task<IReadOnlyList<ToolRegistration>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<ToolRegistration?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<ToolRegistration?> GetByKeyAsync(string key, CancellationToken cancellationToken = default);
    Task<ToolRegistration?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);
    Task SaveAsync(ToolRegistration registration, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
