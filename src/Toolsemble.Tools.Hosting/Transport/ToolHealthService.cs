using System.Diagnostics;

namespace Toolsemble.Tools.Hosting;

public static class ToolHttpClientNames
{
    public const string Hosting = "tool-hosting";
    public const string Proxy = "tool-proxy";
}

/// <summary>Observes the configured upstream health endpoint without granting application access.</summary>
public interface IToolHealthService
{
    Task<ToolHealthResult> CheckAsync(ToolRegistration tool, CancellationToken cancellationToken = default);
}

/// <summary>
/// Performs a bounded HTTP health check through the same approved upstream policy
/// as regular proxy traffic. The host configures the named client and timeout.
/// </summary>
public sealed class ToolHealthService : IToolHealthService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IToolUpstreamPolicy _upstreamPolicy;

    public ToolHealthService(
        IHttpClientFactory httpClientFactory,
        IToolUpstreamPolicy upstreamPolicy)
    {
        _httpClientFactory = httpClientFactory;
        _upstreamPolicy = upstreamPolicy;
    }

    public async Task<ToolHealthResult> CheckAsync(
        ToolRegistration tool,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tool.UpstreamBaseUrl)
            || string.IsNullOrWhiteSpace(tool.HealthPath))
        {
            return new ToolHealthResult(
                ToolHealthStatus.NotConfigured,
                "No health endpoint configured.",
                null,
                null);
        }

        if (!_upstreamPolicy.TryBuild(tool, tool.HealthPath, QueryString.Empty, out var healthUri, out _)
            || healthUri is null)
        {
            return new ToolHealthResult(
                ToolHealthStatus.Unhealthy,
                "Health endpoint configuration is invalid or disallowed.",
                null,
                null);
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, healthUri);
            using var response = await _httpClientFactory
                .CreateClient(ToolHttpClientNames.Hosting)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            stopwatch.Stop();

            return response.IsSuccessStatusCode
                ? new ToolHealthResult(
                    ToolHealthStatus.Healthy,
                    $"HTTP {(int)response.StatusCode}",
                    (int)response.StatusCode,
                    stopwatch.ElapsedMilliseconds)
                : new ToolHealthResult(
                    ToolHealthStatus.Unhealthy,
                    $"HTTP {(int)response.StatusCode}",
                    (int)response.StatusCode,
                    stopwatch.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            return new ToolHealthResult(
                ToolHealthStatus.Unhealthy,
                "Health check timed out.",
                null,
                stopwatch.ElapsedMilliseconds);
        }
        catch (HttpRequestException exception)
        {
            stopwatch.Stop();
            return new ToolHealthResult(
                ToolHealthStatus.Unhealthy,
                exception.Message,
                null,
                stopwatch.ElapsedMilliseconds);
        }
    }
}
