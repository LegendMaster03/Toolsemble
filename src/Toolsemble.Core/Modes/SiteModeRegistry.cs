namespace Toolsemble.Core.Modes;

/// <summary>
/// Immutable registry of normal site modes keyed by stable, deployment-defined identifiers.
/// The generic overload allows a host to extend the shared definition with local metadata.
/// </summary>
public class SiteModeRegistry<TDefinition> : ISiteModeLookup where TDefinition : SiteModeDefinition
{
    private readonly IReadOnlyDictionary<string, TDefinition> _byId;

    public SiteModeRegistry(IEnumerable<TDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var materialized = definitions.ToArray();
        if (materialized.Length == 0)
            throw new InvalidOperationException("At least one site mode must be registered.");

        var duplicate = materialized.GroupBy(definition => definition.Id, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
            throw new InvalidOperationException($"Duplicate site mode id '{duplicate.Key}'.");

        foreach (var definition in materialized)
        {
            if (string.IsNullOrWhiteSpace(definition.Id))
                throw new InvalidOperationException("Site mode ids can not be empty.");
            if (string.IsNullOrWhiteSpace(definition.DisplayName))
                throw new InvalidOperationException($"Site mode '{definition.Id}' must have a display name.");
        }

        All = Array.AsReadOnly(materialized);
        _byId = materialized.ToDictionary(definition => definition.Id, StringComparer.Ordinal);
    }

    public IReadOnlyList<TDefinition> All { get; }

    public bool TryGetById(string id, out TDefinition? definition)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            definition = null;
            return false;
        }

        return _byId.TryGetValue(id, out definition);
    }

    public bool ContainsMode(string id) => TryGetById(id, out _);

    public TDefinition GetById(string id) => TryGetById(id, out var definition)
        ? definition!
        : throw new KeyNotFoundException($"Unknown site mode id '{id}'.");
}

/// <summary>Registry for consumers using the standard framework definition.</summary>
public sealed class SiteModeRegistry(IEnumerable<SiteModeDefinition> definitions)
    : SiteModeRegistry<SiteModeDefinition>(definitions);
