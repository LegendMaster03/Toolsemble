using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Toolsemble.Core.Modes;
using Toolsemble.Identity;

namespace Toolsemble.Tests;

public sealed class AccountAdministrationTests
{
    [Fact]
    public async Task AdministrationUsesPersistedActorRolesAndInvalidatesSessionsOnMutation()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ExampleDb>(options => options.UseSqlite(connection));
        services.AddIdentity<ExampleUser, IdentityRole<Guid>>().AddEntityFrameworkStores<ExampleDb>();
        var modes = new SiteModeRegistry([new("library", "Library", "Library", "library")]);
        var policy = new ScopedRolePolicy([new("library", "Reviewer")]);
        services.AddSingleton<ISiteModeLookup>(modes);
        services.AddSingleton(policy);
        services.AddSingleton(new FrameworkRoleHierarchy(modes.All, policy));
        services.AddScoped<IFrameworkScopedRoleStore<ExampleUser>, FrameworkScopedRoleStore<ExampleUser>>();
        services.AddFrameworkAccountAdministration<ExampleUser, ExampleDb>();
        await using var container = services.BuildServiceProvider();
        await using var scope = container.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ExampleDb>().Database.EnsureCreatedAsync();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ExampleUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var scoped = scope.ServiceProvider.GetRequiredService<IFrameworkScopedRoleStore<ExampleUser>>();
        var administration = scope.ServiceProvider.GetRequiredService<FrameworkAccountAdministration<ExampleUser, ExampleDb>>();
        var owner = NewUser("owner");
        var admin = NewUser("admin");
        var member = NewUser("member");
        foreach (var account in new[] { owner, admin, member })
            Assert.True((await users.CreateAsync(account)).Succeeded);
        foreach (var role in new[] { FrameworkAccountRoles.Owner, FrameworkAccountRoles.Admin })
            Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(role))).Succeeded);
        Assert.True((await users.AddToRoleAsync(owner, FrameworkAccountRoles.Owner)).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, FrameworkAccountRoles.Admin)).Succeeded);

        Assert.Equal(AccountAdministrationOutcomeKind.InvalidRequest,
            (await administration.SetGlobalRoleAsync(owner, member.Id, FrameworkAccountRoles.Owner, true)).Kind);
        Assert.Equal(AccountAdministrationOutcomeKind.Forbidden,
            (await administration.SetGlobalRoleAsync(member, member.Id, FrameworkAccountRoles.GlobalEditor, true)).Kind);
        Assert.Equal(AccountAdministrationOutcomeKind.Forbidden,
            (await administration.SetGlobalRoleAsync(admin, member.Id, FrameworkAccountRoles.Admin, true)).Kind);
        Assert.Equal(AccountAdministrationOutcomeKind.Forbidden,
            (await administration.LockAsync(admin, owner.Id)).Kind);
        Assert.Equal(AccountAdministrationOutcomeKind.Rejected,
            (await administration.LockAsync(admin, admin.Id)).Kind);

        var stamp = member.SecurityStamp;
        Assert.Equal(AccountAdministrationOutcomeKind.Completed,
            (await administration.SetGlobalRoleAsync(admin, member.Id, FrameworkAccountRoles.GlobalEditor, true)).Kind);
        Assert.True(await users.IsInRoleAsync(member, FrameworkAccountRoles.GlobalEditor));
        Assert.NotEqual(stamp, member.SecurityStamp);
        Assert.Equal(AccountAdministrationOutcomeKind.InvalidRequest,
            (await administration.SetScopedRoleAsync(admin, member.Id, "unknown", "Reviewer", true)).Kind);
        Assert.Equal(AccountAdministrationOutcomeKind.Completed,
            (await administration.SetScopedRoleAsync(admin, member.Id, "library", "Reviewer", true)).Kind);
        Assert.True(await scoped.HasRoleAsync(member, "library", "Reviewer"));

        stamp = member.SecurityStamp;
        Assert.Equal(AccountAdministrationOutcomeKind.Completed, (await administration.LockAsync(admin, member.Id)).Kind);
        Assert.True(await users.IsLockedOutAsync(member));
        Assert.NotEqual(stamp, member.SecurityStamp);
        Assert.Equal(AccountAdministrationOutcomeKind.Completed, (await administration.UnlockAsync(admin, member.Id)).Kind);
        Assert.False(await users.IsLockedOutAsync(member));
        var selfInvalidate = await administration.InvalidateSessionsAsync(admin, admin.Id);
        Assert.Equal(AccountAdministrationSessionAction.ReturnToLogin, selfInvalidate.SessionAction);

        Assert.Equal(AccountAdministrationOutcomeKind.Completed,
            (await administration.SetGlobalRoleAsync(owner, member.Id, FrameworkAccountRoles.Admin, true)).Kind);
        Assert.True(await users.IsInRoleAsync(member, FrameworkAccountRoles.Admin));
        var selfRemove = await administration.SetGlobalRoleAsync(owner, owner.Id, FrameworkAccountRoles.GlobalEditor, true);
        Assert.Equal(AccountAdministrationSessionAction.Refresh, selfRemove.SessionAction);
    }

    private static ExampleUser NewUser(string name) => new()
    {
        Id = Guid.NewGuid(), UserName = $"{name}@example.invalid",
        Email = $"{name}@example.invalid", DisplayName = name, EmailConfirmed = true,
        LockoutEnabled = true
    };

    private sealed class ExampleUser : IdentityUser<Guid>, IFrameworkManagedAccount
    {
        public string DisplayName { get; set; } = "";
        public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
        public DateTimeOffset? DeletedAt { get; set; }
        public bool IsInteractiveAccount => DeletedAt is null;
    }
    private sealed class ExampleDb(DbContextOptions<ExampleDb> options)
        : IdentityDbContext<ExampleUser, IdentityRole<Guid>, Guid>(options);
}
