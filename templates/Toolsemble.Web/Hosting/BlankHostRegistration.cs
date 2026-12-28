using Toolsemble.Content;
using Toolsemble.Content.Storage;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Toolsemble.Core.Hosting;
using Toolsemble.Core.Modes;
using Toolsemble.Core.Plugins;
using Toolsemble.Identity;
using Toolsemble.Tools;
using Toolsemble.Tools.Hosting;
using Toolsemble.Tools.Storage;
using Toolsemble.Web.Configuration;

namespace Toolsemble.Web.Hosting;

/// <summary>
/// Composes the blank executable host from reusable libraries. Applications can
/// replace storage, authentication and installed plugins without editing the libraries.
/// </summary>
internal static class BlankHostRegistration
{
    public static IServiceCollection AddBlankToolsembleHost(this IServiceCollection services, IConfiguration configuration, string contentRootPath)
    {
        var modes = SiteModeConfiguration.ReadModes(configuration);
        var hosting = new ModeHostingOptions(configuration);
        var roles = new ScopedRolePolicy();
        var hierarchy = new FrameworkRoleHierarchy(modes, roles);

        // Reject ambiguous host assignments instead of silently choosing a site.
        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mode in modes)
        {
            if (hosting.GetDomains(mode.Id).Count == 0)
                throw new InvalidOperationException($"Mode '{mode.Id}' requires a host binding.");
            foreach (var alias in hosting.GetDomains(mode.Id))
                if (!aliases.Add(alias)) throw new InvalidOperationException($"Duplicate mode host '{alias}'.");
        }

        services.AddSingleton(hosting);
        services.AddSingleton<IReadOnlyList<SiteModeDefinition>>(modes);
        services.AddSingleton(roles);
        services.AddSingleton(hierarchy);
        services.AddSingleton(new FrameworkToolAccessPolicy(hierarchy));
        services.AddSingleton<IToolRequestModeResolver, ConfiguredModeResolver>();
        services.AddSingleton<IToolRegistry, JsonToolRegistry>();
        services.AddSingleton<IToolUpstreamPolicy, ToolUpstreamPolicy>();
        services.AddSingleton<IToolProxyService, FrameworkToolProxyService>();
        services.AddSingleton<IToolHealthService, ToolHealthService>();
        services.AddHttpContextAccessor();
        services.AddScoped<IContentReadScopeAccessor, ConfiguredContentScopeAccessor>();
        services.AddToolsembleContentPublication(new ConfiguredContentSourceRegistry(configuration,
            contentRootPath));
        services.AddScoped<IContentAuthoringRequestAccess, ContentEditorRequestAccess>();
        services.AddScoped<IContentAuthoringService>(provider =>
            new RevisionAuthoringService(provider.GetRequiredService<IContentSourceRegistry>(),
                provider.GetRequiredService<IReadOnlyList<SiteModeDefinition>>()));
        services.AddSingleton<IContentPageComposer, ContentPageComposer>();
        services.AddSingleton<IAuthorizationHandler, ModeEditorAuthorizationHandler>();
        services.AddControllersWithViews().AddToolsembleToolEndpoints()
            .AddApplicationPart(typeof(ContentMediaController).Assembly);
        services.AddSitePlugins([]);

        // No login UI, external account provider or default credential is created.
        // A protected application remains unavailable until the consumer adds authentication.
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            });
        services.AddAuthorization(options => options.AddPolicy("ModeEditor", policy =>
            policy.RequireAuthenticatedUser().AddRequirements(new ModeEditorRequirement())));
        services.AddOptions<ToolProxyOptions>()
            .Bind(configuration.GetSection(ToolProxyOptions.SectionName))
            .Validate(options => options.MaxRequestBodyBytes > 0 && options.RequestTimeout > TimeSpan.Zero)
            .ValidateOnStart();

        // Redirects and upstream cookies must not bypass the host's configured routing boundary.
        services.AddHttpClient(ToolHttpClientNames.Hosting, client => client.Timeout = TimeSpan.FromSeconds(3))
            .ConfigurePrimaryHttpMessageHandler(RestrictedHandler);
        services.AddHttpClient(ToolHttpClientNames.Proxy, (provider, client) =>
            client.Timeout = provider.GetRequiredService<IOptions<ToolProxyOptions>>().Value.RequestTimeout)
            .ConfigurePrimaryHttpMessageHandler(RestrictedHandler);
        return services;
    }

    private static HttpMessageHandler RestrictedHandler() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    };
}
