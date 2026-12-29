using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;
using Toolsemble.OperatorRuntime.AgentProtocol;
using Toolsemble.OperatorRuntime.Api;
using Toolsemble.OperatorRuntime.Browser;
using Toolsemble.OperatorRuntime.Configuration;
using Toolsemble.OperatorRuntime.Security;
using Toolsemble.OperatorRuntime.Site;

namespace Toolsemble.OperatorRuntime;

/// <summary>
/// Opt-in composition for a dedicated operator service, not the public Site process.
/// The installation supplies its own configuration and service-principal credentials.
/// </summary>
public static class OperatorRuntimeHosting
{
    public static IServiceCollection AddToolsembleOperatorRuntime(
        this IServiceCollection services, OperatorRuntimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.OperatorToken))
            throw new ArgumentException("A Site operator credential is required.", nameof(options));
        if (!options.SmokeMode &&
            (string.IsNullOrWhiteSpace(options.RuntimeApiToken) ||
             string.Equals(options.RuntimeApiToken, options.OperatorToken, StringComparison.Ordinal)))
            throw new ArgumentException("Service mode requires a separate runtime-control credential.", nameof(options));

        services.AddSingleton(options);
        services.AddSingleton<NavigationPolicy>();
        // Operator credentials must not follow redirects or enter a shared cookie jar.
        services.AddHttpClient<OperatorBootstrapClient>(client =>
            client.Timeout = TimeSpan.FromSeconds(15))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false
            });
        services.AddSingleton<BrowserSessionManager>();
        services.AddSingleton<IBrowserOperations>(provider =>
            provider.GetRequiredService<BrowserSessionManager>());
        services.AddMcpServer()
            .WithHttpTransport(transport => transport.SessionMode = HttpServerSessionMode.Stateless)
            .WithTools<BrowserMcpTools>();
        return services;
    }

    /// <summary>
    /// Starts the authenticated browser and either serves the runtime endpoints or
    /// performs an explicitly requested, read-only smoke navigation sequence.
    /// </summary>
    public static async Task RunToolsembleOperatorRuntimeAsync(
        this WebApplication app, params string[] smokePaths)
    {
        var options = app.Services.GetRequiredService<OperatorRuntimeOptions>();
        app.UseMiddleware<RuntimeApiAuthenticationMiddleware>();
        var browser = app.Services.GetRequiredService<BrowserSessionManager>();
        try
        {
            await browser.InitializeAsync(app.Lifetime.ApplicationStopping);
            if (options.SmokeMode)
            {
                var status = await browser.GetStatusAsync();
                Console.WriteLine($"Operator: {status.OperatorDisplayName} ({status.OperatorUserId})");
                await browser.NavigateAsync("/");
                Console.WriteLine("Site home navigation: OK");
                foreach (var path in smokePaths)
                {
                    await browser.NavigateAsync(path);
                    // Do not print configured paths, which could contain private query data.
                    Console.WriteLine("Configured Site navigation: OK");
                }
                Console.WriteLine("Operator Runtime smoke test: OK");
                return;
            }

            app.MapGet("/health/live", () => Results.Ok(new { processAlive = true }));
            app.MapGet("/health/ready", async (IBrowserOperations operations, CancellationToken ct) =>
            {
                var status = await operations.GetStatusAsync(ct);
                var body = new
                {
                    processAlive = true,
                    browserInitialized = status.PlaywrightInitialized && status.ChromiumRunning,
                    siteSessionAvailable = status.AuthenticatedSessionAvailable
                };
                return body.browserInitialized && body.siteSessionAvailable
                    ? Results.Ok(body)
                    : Results.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable);
            });

            app.MapBrowserApi();
            app.MapMcp("/mcp");
            await app.RunAsync();
        }
        finally
        {
            await browser.DisposeAsync();
        }
    }
}
