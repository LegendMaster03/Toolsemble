using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Toolsemble.Identity.AccountLinks;

/// <summary>
/// Registers shared account-link providers. OpenIddict token storage is
/// intentionally disabled so the host persists identity associations rather
/// than provider access or refresh tokens.
/// </summary>
public static class AccountLinkingServiceCollectionExtensions
{
    public static IServiceCollection AddAccountLinking(this IServiceCollection services, AccountLinkWireNames? names = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (names is null)
        {
            services.TryAddSingleton(AccountLinkWireNames.Default);
        }
        else
        {
            services.Replace(ServiceDescriptor.Singleton(names));
        }
        services.TryAddSingleton<IAccountLinkProviderCatalog, AccountLinkProviderCatalog>();
        return services;
    }

    /// <summary>Register the workflow against the same scoped EF context used by Identity.</summary>
    public static IServiceCollection AddAccountLinkWorkflow<TUser, TActivation, TContext>(
        this IServiceCollection services, AccountLinkWireNames? names = null)
        where TUser : IdentityUser<Guid>, IFrameworkManagedAccount
        where TActivation : FrameworkAccountLinkModeActivation, new()
        where TContext : DbContext
    {
        services.AddAccountLinking(names);
        services.TryAddScoped<AccountLinkWorkflow<TUser, TActivation, TContext>>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAccountDeletionCleanup<TUser>, AccountLinkDeletionCleanup<TUser, TActivation, TContext>>());
        return services;
    }

    public static IServiceCollection AddOpenIddictAccountLinking(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (services.Any(static descriptor =>
            descriptor.ServiceType == typeof(OpenIddictAccountLinkingRegistrationMarker)))
        {
            return services;
        }

        services.AddSingleton(new OpenIddictAccountLinkingRegistrationMarker());

        services.AddOpenIddict()
            .AddClient(options =>
            {
                // Account linking stores no provider access/refresh tokens. State tokens are
                // self-contained Data Protection payloads; one-time application nonces stored
                // in ASP.NET Identity preserve replay protection at the linking boundary.
                options.DisableTokenStorage();
                options.UseDataProtection();

                // OpenIddict requires an encryption credential for interactive client
                // operations. Account links are transient and provider access/refresh
                // tokens are never persisted, so a process-local credential is sufficient:
                // a restart may invalidate an in-flight link attempt, but never an
                // established account link.
                options.AddEphemeralEncryptionKey();
                options.AddEphemeralSigningKey();

                options.UseAspNetCore()
                    .EnableRedirectionEndpointPassthrough();

                options.UseSystemNetHttp();
                options.UseWebProviders();
            });

        return services;
    }

    public static IServiceCollection AddOAuthAccountLinkProvider(
        this IServiceCollection services,
        AccountLinkProviderDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(descriptor);

        services.AddAccountLinking();
        services.AddSingleton<IAccountLinkProvider>(provider =>
            new OAuthAccountLinkProvider(descriptor, provider.GetRequiredService<AccountLinkWireNames>()));
        return services;
    }

    public static IServiceCollection AddOpenIddictAccountLinkProvider(
        this IServiceCollection services,
        AccountLinkProviderDescriptor descriptor,
        string landingPath = "/account")
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(descriptor);

        services.AddAccountLinking();
        services.AddOpenIddictAccountLinking();
        services.AddSingleton<IAccountLinkProvider>(provider =>
            new OpenIddictAccountLinkProvider(descriptor, provider.GetRequiredService<AccountLinkWireNames>(), landingPath));
        return services;
    }
}


internal sealed class OpenIddictAccountLinkingRegistrationMarker
{
}
