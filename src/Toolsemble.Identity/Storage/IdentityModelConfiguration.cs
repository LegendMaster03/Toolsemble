using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Toolsemble.Identity;

/// <summary>Shared relational identity mappings. The consuming host owns concrete entities and migrations.</summary>
public static class IdentityModelConfiguration
{
    public static void ConfigureFrameworkAccounts<TUser, TKind>(
        this ModelBuilder builder,
        Expression<Func<TUser, TKind>> accountKind,
        TKind defaultKind,
        Expression<Func<TUser, string>> displayName,
        int displayNameMaxLength,
        Expression<Func<TUser, DateTimeOffset>> createdAt)
        where TUser : IdentityUser<Guid>
        where TKind : struct, Enum
    {
        builder.Entity<TUser>(user =>
        {
            user.Property(accountKind)
                .HasConversion<int>()
                .HasDefaultValue(defaultKind)
                .IsRequired();
            user.Property(displayName)
                .HasMaxLength(displayNameMaxLength)
                .IsRequired();

            user.Property(createdAt)
                .IsRequired();

            user.HasIndex(value => value.NormalizedEmail)
                .HasDatabaseName("EmailIndex")
                .IsUnique();
        });

    }

    public static void ConfigureAccountLinkActivations<TUser, TActivation>(this ModelBuilder builder)
        where TUser : IdentityUser<Guid>
        where TActivation : FrameworkAccountLinkModeActivation
    {
        builder.Entity<TActivation>(activation =>
        {
            activation.ToTable("AccountLinkModeActivations");
            activation.HasKey(value => new { value.UserId, value.ModeId, value.ProviderId });
            activation.Property(value => value.ModeId)
                .HasMaxLength(FrameworkAccountLinkModeActivation.ModeIdMaxLength)
                .IsRequired();
            activation.Property(value => value.ProviderId)
                .HasMaxLength(FrameworkAccountLinkModeActivation.ProviderIdMaxLength)
                .IsRequired();
            activation.Property(value => value.ResourceId)
                .HasMaxLength(FrameworkAccountLinkModeActivation.ResourceIdMaxLength)
                .IsRequired();
            activation.Property(value => value.ActivatedAt)
                .IsRequired();
            activation.HasIndex(value => new { value.ModeId, value.ProviderId });
            activation.HasIndex(value => new { value.UserId, value.ProviderId });
            activation.HasOne<TUser>()
                .WithMany()
                .HasForeignKey(value => value.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

    }
}
