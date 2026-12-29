using Microsoft.AspNetCore.Http;
using Toolsemble.Core.Modes;

namespace Toolsemble.Core.Hosting;

/// <summary>Names of the framework's existing preview cookies. Their values never grant authority.</summary>
public static class PreviewCookieNames
{
    public const string Mode = "DevelopmentPreviewSiteMode";
    public const string IncludeUnlisted = "DevelopmentIncludeUnlistedArticles";
    public const string ContentSources = "DevelopmentEnabledContentSources";
    public const string NoContentSources = "__none__";
}

public enum ModeRequestState
{
    Normal,
    TrustedPreview,
    Fallback
}

/// <summary>Resolved mode and preview state, independent of any installation's legacy mode enum.</summary>
public sealed record ModeRequestResolution<TMode>(
    TMode? ActiveMode,
    ModeRequestState State,
    bool IncludeUnlisted,
    bool HasContentSourceOverride,
    IReadOnlySet<string> EnabledContentSources,
    bool IsAllowedInRequest,
    bool RouteRestrictionMismatch)
    where TMode : SiteModeDefinition;

/// <summary>
/// Resolves normal host identity, trusted preview selection, and route visibility.
/// The host supplies trusted-access and authorization decisions; preview cookies
/// can select a scope only after the relevant authority has been established.
/// </summary>
public sealed class ModeRequestEvaluator<TMode>(
    ModeHostingOptions options,
    ModeRouteOwnership routes,
    Func<string, TMode?> findMode,
    string syntheticModeId = "development",
    string syntheticAssetFolder = "development")
    where TMode : SiteModeDefinition
{
    /// <summary>Resolves request state and route ownership. Preview cookies have no effect without trusted access.</summary>
    public ModeRequestResolution<TMode> Evaluate(
        HttpContext context,
        bool hasTrustedAccess,
        bool hasDeveloperAccess,
        Func<TMode?, bool> canPreviewUnlisted)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(canPreviewUnlisted);

        hasDeveloperAccess &= hasTrustedAccess;
        TMode? activeMode;
        ModeRequestState state;

        if (hasTrustedAccess)
        {
            var selectedId = context.Request.Cookies[PreviewCookieNames.Mode] ?? syntheticModeId;
            activeMode = string.Equals(selectedId, syntheticModeId, StringComparison.Ordinal)
                ? null
                : findMode(selectedId);
            state = ModeRequestState.TrustedPreview;
        }
        else
        {
            var hostedId = options.ResolveModeId(context.Request.Host.Host);
            activeMode = hostedId is null ? null : findMode(hostedId);
            state = activeMode is null ? ModeRequestState.Fallback : ModeRequestState.Normal;
        }

        var includeUnlisted = hasTrustedAccess
            && canPreviewUnlisted(activeMode)
            && string.Equals(context.Request.Cookies[PreviewCookieNames.IncludeUnlisted], "true", StringComparison.OrdinalIgnoreCase);
        var sourceSelection = GetEnabledContentSources(context, hasDeveloperAccess);
        var path = context.Request.Path;
        var allowedInLiveMode = activeMode is not null
            ? routes.IsAllowedInMode(path, activeMode)
            : routes.IsAllowedInFrameworkFallback(path);
        var allowedInRequest = state == ModeRequestState.TrustedPreview
            ? routes.IsAllowedInSyntheticMode(path, syntheticAssetFolder, activeMode)
            : allowedInLiveMode;

        return new(
            activeMode,
            state,
            includeUnlisted,
            sourceSelection.HasOverride,
            sourceSelection.EnabledSources,
            allowedInRequest,
            hasDeveloperAccess && !allowedInLiveMode);
    }

    private static (bool HasOverride, IReadOnlySet<string> EnabledSources) GetEnabledContentSources(
        HttpContext context, bool hasDeveloperAccess)
    {
        var raw = hasDeveloperAccess ? context.Request.Cookies[PreviewCookieNames.ContentSources] : null;
        if (raw is null)
            return (false, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        if (string.Equals(raw, PreviewCookieNames.NoContentSources, StringComparison.Ordinal))
            return (true, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        return (true, new HashSet<string>(
            raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase));
    }
}
