using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Toolsemble.Tools.Hosting;

public static class ToolHostingEndpointRegistration
{
    /// <summary>Registers shared MVC endpoints and default capability services. The host must
    /// provide its registry, trusted mode resolver, role hierarchy, access policy and proxy.</summary>
    public static IMvcBuilder AddToolsembleToolEndpoints(this IMvcBuilder builder)
    {
        builder.AddApplicationPart(typeof(ToolHostApiController).Assembly);
        var services = builder.Services;
        services.TryAddSingleton<ToolWireHeaders>();
        services.TryAddSingleton<ScopedRolePolicy>();
        services.TryAddSingleton<IToolTicketService<FrameworkToolAuthenticationContext>, ToolTicketStore<FrameworkToolAuthenticationContext>>();
        services.TryAddSingleton<IToolTicketService<ToolLifecycleContext>, ToolTicketStore<ToolLifecycleContext>>();
        services.TryAddSingleton<IToolDelegationCapabilities<FrameworkToolAuthenticationContext>, FrameworkToolDelegationCapabilityService<FrameworkToolAuthenticationContext>>();
        services.TryAddScoped<FrameworkToolAuthenticationContextFactory>();
        services.TryAddScoped<IFrameworkToolAuthenticationContextProvider, DefaultToolAuthenticationContextProvider>();
        return builder;
    }
}
