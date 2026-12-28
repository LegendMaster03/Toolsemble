using Microsoft.AspNetCore.Http;
using Toolsemble.Core.Modes;

namespace Toolsemble.Core.Hosting;

/// <summary>
/// Checks which routes belong to the shared framework, a normal site mode, or a
/// synthetic runtime state. Route ownership is a visibility boundary; endpoint
/// authentication and authorization remain separate responsibilities.
/// </summary>
public sealed class ModeRouteOwnership
{
    private readonly string _stylesheetAssembly;
    private readonly string _fallbackAssetFolder;
    private readonly HashSet<string> _sharedAssetPackages;

    public ModeRouteOwnership(string stylesheetAssembly = "Toolsemble", string fallbackAssetFolder = "unassigned",
        IEnumerable<string>? sharedAssetPackages = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stylesheetAssembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(fallbackAssetFolder);
        _stylesheetAssembly = stylesheetAssembly.ToLowerInvariant();
        _fallbackAssetFolder = fallbackAssetFolder;
        // A host must explicitly designate library static assets as shared. Merely
        // referencing a Razor package does not make all of its routes mode-agnostic.
        _sharedAssetPackages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in sharedAssetPackages ?? [])
        {
            if (string.IsNullOrWhiteSpace(package) || package is "." or ".."
                || package.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '.' and not '-' and not '_'))
                throw new ArgumentException("Shared static asset package names must be simple assembly identifiers.", nameof(sharedAssetPackages));
            _sharedAssetPackages.Add(package);
        }
    }

    public bool IsModeAdaptivePath(PathString path)
    {
        return IsModeAdaptivePath(path.ToString().ToLowerInvariant());
    }

    public bool IsAllowedInMode(PathString path, SiteModeDefinition mode)
    {
        ArgumentNullException.ThrowIfNull(mode);

        var normalizedPath = NormalizePath(path);
        return IsSharedStandardModePath(normalizedPath)
            || IsModeAssetPath(normalizedPath, mode.AssetFolder)
            || mode.OwnedRoutePrefixes.Any(prefix => IsPathWithinPrefix(normalizedPath, prefix))
            || mode.AdditionalAssetPaths.Contains(normalizedPath, StringComparer.OrdinalIgnoreCase);
    }

    public bool IsAllowedInFrameworkFallback(PathString path)
    {
        var normalizedPath = NormalizePath(path);
        return IsFallbackPath(normalizedPath)
            || IsContentMediaPath(normalizedPath)
            || IsSharedStaticAssetPath(normalizedPath)
            || IsPluginPath(normalizedPath)
            || IsFrameworkAssetPath(normalizedPath, _fallbackAssetFolder)
            || IsSharedSystemPath(normalizedPath);
    }

    public bool IsAllowedInSyntheticMode(
        PathString path,
        string syntheticAssetFolder,
        SiteModeDefinition? previewMode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(syntheticAssetFolder);

        var normalizedPath = NormalizePath(path);
        var selectedModeAllowsPath = previewMode is not null && IsAllowedInMode(path, previewMode);

        return selectedModeAllowsPath
            || IsSharedStandardModePath(normalizedPath)
            || IsFrameworkAssetPath(normalizedPath, syntheticAssetFolder);
    }

    private static string NormalizePath(PathString path) =>
        path.ToString().ToLowerInvariant();

    private bool IsSharedStandardModePath(string path)
    {
        return IsModeAdaptivePath(path)
            || IsContentMediaPath(path)
            || IsSharedStaticAssetPath(path)
            || IsPluginPath(path)
            || IsFrameworkAssetPath(path, _fallbackAssetFolder)
            || IsSharedSystemPath(path);
    }

    private static bool IsModeAdaptivePath(string path)
    {
        return path == "/"
            || path == "/articles"
            || path.StartsWith("/articles/")
            || path == "/tools"
            || path.StartsWith("/tools/", StringComparison.Ordinal)
            || path == "/tool-modules"
            || path.StartsWith("/tool-modules/", StringComparison.Ordinal)
            || path == "/tool-host"
            || path.StartsWith("/tool-host/", StringComparison.Ordinal);
    }

    private static bool IsSharedSystemPath(string path)
    {
        return path == "/health"
            || path == "/robots.txt"
            || path == "/sitemap.xml"
            || path == "/site.txt"
            || path == "/llms.txt"
            || path == "/development-preview"
            || IsToolHostIntrospectionPath(path)
            || IsToolHostDelegatedUpstreamPath(path)
            || IsToolHostPrivateTunnelTicketPath(path)
            || path == "/operator"
            || path.StartsWith("/operator/", StringComparison.Ordinal)
            || path == "/account"
            || path.StartsWith("/account/", StringComparison.Ordinal)
            || path == "/editor"
            || path.StartsWith("/editor/", StringComparison.Ordinal)
            || path == "/admin"
            || path.StartsWith("/admin/", StringComparison.Ordinal)
            || path == "/development"
            || path.StartsWith("/development/", StringComparison.Ordinal)
            || path == "/home/notfoundpage"
            || path == "/home/error"
            || path == "/home/routeresolutionissue";
    }

    private static bool IsToolHostIntrospectionPath(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 4
            && string.Equals(segments[0], "tool-host", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(segments[1])
            && string.Equals(segments[2], "api", StringComparison.Ordinal)
            && string.Equals(segments[3], "introspect", StringComparison.Ordinal)
            || segments.Length == 5
            && string.Equals(segments[0], "tool-host", StringComparison.Ordinal)
            && string.Equals(segments[1], "registrations", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(segments[2])
            && string.Equals(segments[3], "api", StringComparison.Ordinal)
            && string.Equals(segments[4], "introspect", StringComparison.Ordinal);
    }

    private static bool IsToolHostDelegatedUpstreamPath(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 6
            && string.Equals(segments[0], "tool-host", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(segments[1])
            && string.Equals(segments[2], "api", StringComparison.Ordinal)
            && string.Equals(segments[3], "delegate", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(segments[4])
            && string.Equals(segments[5], "upstream", StringComparison.Ordinal)
            || segments.Length >= 7
            && string.Equals(segments[0], "tool-host", StringComparison.Ordinal)
            && string.Equals(segments[1], "registrations", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(segments[2])
            && string.Equals(segments[3], "api", StringComparison.Ordinal)
            && string.Equals(segments[4], "delegate", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(segments[5])
            && string.Equals(segments[6], "upstream", StringComparison.Ordinal);
    }

    private static bool IsToolHostPrivateTunnelTicketPath(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 6
            && string.Equals(segments[0], "tool-host", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(segments[1])
            && string.Equals(segments[2], "api", StringComparison.Ordinal)
            && string.Equals(segments[3], "private-tunnel", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(segments[4])
            && string.Equals(segments[5], "ticket", StringComparison.Ordinal)
            || segments.Length == 7
            && string.Equals(segments[0], "tool-host", StringComparison.Ordinal)
            && string.Equals(segments[1], "registrations", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(segments[2])
            && string.Equals(segments[3], "api", StringComparison.Ordinal)
            && string.Equals(segments[4], "private-tunnel", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(segments[5])
            && string.Equals(segments[6], "ticket", StringComparison.Ordinal);
    }

    private static bool IsContentMediaPath(string path)
    {
        return path.StartsWith("/content/media/", StringComparison.Ordinal);
    }

    private static bool IsPluginPath(string path) =>
        path.StartsWith("/plugins/", StringComparison.Ordinal);

    private static bool IsFallbackPath(string path) => path == "/";

    private bool IsSharedStaticAssetPath(string path)
    {
        return path.StartsWith("/css/")
            || path.StartsWith("/js/")
            || path.StartsWith("/lib/")
            || path.StartsWith("/shared/")
            || IsSharedPackageAssetPath(path)
            || path == $"/{_stylesheetAssembly}.styles.css"
            || (path.StartsWith($"/{_stylesheetAssembly}.", StringComparison.Ordinal)
                && path.EndsWith(".styles.css", StringComparison.Ordinal))
            || path.StartsWith("/favicon");
    }

    private bool IsSharedPackageAssetPath(string path)
    {
        const string prefix = "/_content/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var separator = path.IndexOf('/', prefix.Length);
        return separator > prefix.Length && separator < path.Length - 1
            && _sharedAssetPackages.Contains(path[prefix.Length..separator]);
    }

    private static bool IsModeAssetPath(string path, string assetFolder) =>
        !string.IsNullOrWhiteSpace(assetFolder)
        && path.StartsWith($"/site-modes/{assetFolder.Trim('/')}/", StringComparison.OrdinalIgnoreCase);

    private static bool IsFrameworkAssetPath(string path, string assetFolder) =>
        IsModeAssetPath(path, assetFolder);

    private static bool IsPathWithinPrefix(string path, string prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
        {
            return false;
        }

        var normalizedPrefix = prefix.Trim().ToLowerInvariant();
        if (!normalizedPrefix.StartsWith('/'))
        {
            normalizedPrefix = $"/{normalizedPrefix}";
        }

        normalizedPrefix = normalizedPrefix.TrimEnd('/');
        return path == normalizedPrefix
            || path.StartsWith($"{normalizedPrefix}/", StringComparison.Ordinal);
    }
}
