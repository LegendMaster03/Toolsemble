using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Toolsemble.Identity;

public static class AccountDeletionRegistration
{
    /// <summary>Enable the standard deletion service for a host's existing scoped Identity context.</summary>
    public static IServiceCollection AddFrameworkAccountDeletion<TUser, TContext>(this IServiceCollection services)
        where TUser : IdentityUser<Guid>, IFrameworkManagedAccount
        where TContext : IdentityDbContext<TUser, IdentityRole<Guid>, Guid>
    {
        services.TryAddScoped<FrameworkAdministratorGuard<TUser>>();
        services.TryAddScoped<FrameworkAccountDeletionService<TUser, TContext>>();
        return services;
    }
}
