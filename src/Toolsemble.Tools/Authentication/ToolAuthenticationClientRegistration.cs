using Microsoft.Extensions.DependencyInjection;

namespace Toolsemble.Tools;

public static class ToolAuthenticationClientRegistration
{
    /// <summary>
    /// Opt-in Tool-side authentication client. This does not register HTTP routes,
    /// an ambient authentication principal, or any authorization to Tool data.
    /// </summary>
    public static IServiceCollection AddToolsembleAuthenticationClient<TContext>(
        this IServiceCollection services,
        ToolAuthenticationClientOptions options)
        where TContext : FrameworkToolAuthenticationContext
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        services.AddHttpClient(ToolAuthenticationClient<TContext>.HttpClientName,
                client => client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false
            })
            // Authorization tokens must not appear in HTTP client trace logs.
            .RedactLoggedHeaders(_ => true);
        services.AddScoped<IToolAuthenticationClient<TContext>>(provider =>
            new ToolAuthenticationClient<TContext>(provider.GetRequiredService<IHttpClientFactory>(), options));
        return services;
    }
}
