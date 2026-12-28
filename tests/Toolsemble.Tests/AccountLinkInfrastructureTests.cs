using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Toolsemble.Identity;
using Toolsemble.Identity.AccountLinks;

namespace Toolsemble.Tests;

public sealed class AccountLinkInfrastructureTests
{
    [Fact]
    public void ProviderRegistrationUsesInstallationNamesAndRejectsDuplicates()
    {
        var names = new AccountLinkWireNames("custom.provider", "custom.user",
            "custom.mode", "custom.nonce", "Custom.Links");
        var services = new ServiceCollection();
        services.AddAccountLinking(names);
        services.AddOAuthAccountLinkProvider(new("example", "Example", "ExampleAuth", AccountLinkProtocol.OAuth));
        using var provider = services.BuildServiceProvider();
        var catalog = provider.GetRequiredService<IAccountLinkProviderCatalog>();
        Assert.True(catalog.TryGet("EXAMPLE", out var adapter));
        var user = Guid.NewGuid();
        var challenge = adapter.CreateChallengeProperties(user, "nonce-value", "/link/callback");
        Assert.Equal(user.ToString("D"), challenge.Items[names.UserId]);
        Assert.Equal("nonce-value", challenge.Items[names.Nonce]);
        Assert.Equal("/link/callback", challenge.RedirectUri);
        Assert.DoesNotContain(AccountLinkWireNames.Default.Nonce, challenge.Items.Keys);
        Assert.Throws<InvalidOperationException>(() => new AccountLinkProviderCatalog([adapter, adapter]));
    }

    [Fact]
    public void OpenIddictLandingPathCanBeConfiguredWithoutAllowingExternalRedirects()
    {
        var descriptor = new AccountLinkProviderDescriptor("example", "Example", "ExampleAuth", AccountLinkProtocol.OpenIddict);
        var adapter = new OpenIddictAccountLinkProvider(descriptor, landingPath: "/profile");
        Assert.Equal("/profile", adapter.CreateChallengeProperties(Guid.NewGuid(), "nonce", "/link/callback").RedirectUri);
        Assert.Throws<ArgumentException>(() => new OpenIddictAccountLinkProvider(descriptor, landingPath: "//example.com"));
        Assert.Throws<ArgumentException>(() => new OpenIddictAccountLinkProvider(descriptor, landingPath: "https://example.com"));
    }

    [Fact]
    public async Task SharedActivationSchemaKeepsGlobalAccountAndModeResourcesSeparate()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new ExampleDb(new DbContextOptionsBuilder<ExampleDb>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var account = new ExampleUser { Id = Guid.NewGuid(), DisplayName = "Example", NormalizedEmail = "EXAMPLE@TEST" };
        db.Users.Add(account);
        db.Activations.AddRange(
            new ExampleActivation { UserId = account.Id, ModeId = "library", ProviderId = "example", ResourceId = "one" },
            new ExampleActivation { UserId = account.Id, ModeId = "museum", ProviderId = "example", ResourceId = "two" });
        await db.SaveChangesAsync();
        Assert.Equal(2, await db.Activations.CountAsync());
        db.Activations.Remove(await db.Activations.SingleAsync(a => a.ModeId == "library"));
        await db.SaveChangesAsync();
        Assert.Equal("two", (await db.Activations.SingleAsync()).ResourceId);
        Assert.Single(await db.Users.ToListAsync());
        db.Users.Remove(account);
        await db.SaveChangesAsync();
        Assert.Empty(await db.Activations.ToListAsync());
    }

    private enum ExampleKind { Human, Service }
    private sealed class ExampleUser : IdentityUser<Guid>
    {
        public ExampleKind Kind { get; set; }
        public string DisplayName { get; set; } = "";
        public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    }
    private sealed class ExampleActivation : FrameworkAccountLinkModeActivation { }
    private sealed class ExampleDb(DbContextOptions<ExampleDb> options)
        : IdentityDbContext<ExampleUser, IdentityRole<Guid>, Guid>(options)
    {
        public DbSet<ExampleActivation> Activations => Set<ExampleActivation>();
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.ConfigureFrameworkAccounts<ExampleUser, ExampleKind>(u => u.Kind, ExampleKind.Human,
                u => u.DisplayName, 80, u => u.CreatedAt);
            builder.ConfigureAccountLinkActivations<ExampleUser, ExampleActivation>();
        }
    }
}
