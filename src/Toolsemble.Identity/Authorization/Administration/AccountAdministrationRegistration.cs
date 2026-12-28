using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Toolsemble.Identity;

public static class AccountAdministrationRegistration
{
    /// <summary>
    /// Register privileged account operations. This adds no routes or authorization
    /// policy. The host must supply its mode registry, scoped role store and policy,
    /// role hierarchy, and trusted administrative authorization.
    /// </summary>
    public static IServiceCollection AddFrameworkAccountAdministration<TUser, TContext>(this IServiceCollection services)
        where TUser : IdentityUser<Guid>, IFrameworkManagedAccount
        where TContext : IdentityDbContext<TUser, IdentityRole<Guid>, Guid>
    {
        services.AddFrameworkAccountDeletion<TUser, TContext>();
        services.TryAddScoped<FrameworkAccountAdministration<TUser, TContext>>();
        return services;
    }
}
