using Toolsemble.Core.Modes;

namespace Toolsemble.Web.Configuration;

/// <summary>
/// Reads explicitly declared normal sites. An empty installation is valid and
/// resolves only to the fallback home; adding a mode requires its host binding.
/// </summary>
internal static class SiteModeConfiguration
{
    public static SiteModeDefinition[] ReadModes(IConfiguration configuration) =>
        configuration.GetSection("SiteModes").GetChildren().Select(section =>
        {
            var id = section.Key;
            var displayName = section["DisplayName"];
            if (string.IsNullOrWhiteSpace(displayName) ||
                id.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
                throw new InvalidOperationException($"Invalid mode registration '{id}'.");
            return new SiteModeDefinition(id, displayName, id, id);
        }).ToArray();
}
