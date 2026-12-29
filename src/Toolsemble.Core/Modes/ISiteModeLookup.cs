namespace Toolsemble.Core.Modes;

/// <summary>Stable-ID lookup for services that only need to validate mode existence.</summary>
public interface ISiteModeLookup
{
    bool ContainsMode(string id);
}
