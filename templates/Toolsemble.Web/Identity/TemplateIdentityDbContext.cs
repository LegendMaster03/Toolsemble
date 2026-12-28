using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Toolsemble.Identity;

namespace Toolsemble.Web.Identity;

/// <summary>The starter owns its concrete schema separately from content storage.
/// Deployments should adopt versioned migrations when extending the identity model.</summary>
public sealed class TemplateIdentityDbContext(DbContextOptions<TemplateIdentityDbContext> options)
    : IdentityDbContext<TemplateAccount, IdentityRole<Guid>, Guid>(options)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ConfigureFrameworkAccounts<TemplateAccount, TemplateAccountKind>(
            account => account.AccountKind, TemplateAccountKind.Human,
            account => account.DisplayName, FrameworkAccountLimits.DisplayNameMaxLength,
            account => account.CreatedAt);
    }
}
