using Microsoft.Extensions.Options;

namespace Toolsemble.OperatorRuntime.Configuration;

public sealed class OperatorRuntimeOptions
{
    public required Uri SiteUri { get; init; }
    public required string OperatorToken { get; init; }
    public string? RuntimeApiToken { get; init; }
    public bool SmokeMode { get; init; }
    public bool Headless { get; init; } = true;
    public TimeSpan BrowserTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public static OperatorRuntimeOptions FromConfiguration(IConfiguration configuration, bool smokeMode, string prefix = "TOOLSEMBLE_")
    {
        var siteValue = configuration[prefix + "SITE_URL"];
        if (string.IsNullOrWhiteSpace(siteValue))
        {
            throw Validation($"{prefix}SITE_URL is required.");
        }

        if (!Uri.TryCreate(siteValue, UriKind.Absolute, out var siteUri)
            || (siteUri.Scheme != Uri.UriSchemeHttps && siteUri.Scheme != Uri.UriSchemeHttp)
            || !string.IsNullOrEmpty(siteUri.UserInfo)
            || !string.IsNullOrEmpty(siteUri.Query)
            || !string.IsNullOrEmpty(siteUri.Fragment)
            || (siteUri.AbsolutePath != "/" && siteUri.AbsolutePath.Length != 0))
        {
            throw Validation(
                $"{prefix}SITE_URL must be an absolute HTTP(S) Site origin without credentials, path, query, or fragment.");
        }

        if (siteUri.Scheme == Uri.UriSchemeHttp && !siteUri.IsLoopback)
        {
            throw Validation($"{prefix}SITE_URL must use HTTPS except for loopback development/test Sites.");
        }

        var operatorToken = configuration[prefix + "OPERATOR_TOKEN"];
        if (string.IsNullOrWhiteSpace(operatorToken))
        {
            throw Validation($"{prefix}OPERATOR_TOKEN is required.");
        }

        var runtimeApiToken = configuration[prefix + "RUNTIME_API_TOKEN"];
        if (!smokeMode && string.IsNullOrWhiteSpace(runtimeApiToken))
        {
            throw Validation($"{prefix}RUNTIME_API_TOKEN is required when running the service.");
        }

        if (!smokeMode && string.Equals(runtimeApiToken, operatorToken, StringComparison.Ordinal))
            throw Validation($"{prefix}RUNTIME_API_TOKEN must be different from {prefix}OPERATOR_TOKEN.");

        var headless = !bool.TryParse(configuration[prefix + "BROWSER_HEADLESS"], out var configuredHeadless)
            || configuredHeadless;

        var timeout = TimeSpan.FromSeconds(30);
        if (int.TryParse(configuration[prefix + "BROWSER_TIMEOUT_SECONDS"], out var timeoutSeconds)
            && timeoutSeconds > 0)
        {
            timeout = TimeSpan.FromSeconds(timeoutSeconds);
        }

        return new OperatorRuntimeOptions
        {
            SiteUri = new Uri(siteUri.GetLeftPart(UriPartial.Authority) + "/", UriKind.Absolute),
            OperatorToken = operatorToken,
            RuntimeApiToken = runtimeApiToken,
            SmokeMode = smokeMode,
            Headless = headless,
            BrowserTimeout = timeout
        };
    }

    private static OptionsValidationException Validation(string failure) =>
        new(nameof(OperatorRuntimeOptions), typeof(OperatorRuntimeOptions), [failure]);
}
