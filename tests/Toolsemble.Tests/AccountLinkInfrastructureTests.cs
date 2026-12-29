using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Toolsemble.Core.Modes.Connections;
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

    [Fact]
    public async Task WorkflowEnforcesCallbackOwnershipAndNonceAndSeparatesModeActivation()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var names = new AccountLinkWireNames("legacy.provider", "legacy.user", "legacy.mode", "legacy.nonce", "Legacy.Links");
        var adapter = new ExampleProvider(names);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ExampleDb>(options => options.UseSqlite(connection));
        services.AddIdentityCore<ExampleUser>().AddEntityFrameworkStores<ExampleDb>();
        services.AddSingleton<IAccountLinkProvider>(adapter);
        services.AddSingleton<IModeExternalConnectionRegistry>(new ExampleConnections());
        services.AddAccountLinkWorkflow<ExampleUser, ExampleActivation, ExampleDb>(names);
        await using var container = services.BuildServiceProvider();
        await using var scope = container.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExampleDb>();
        await db.Database.EnsureCreatedAsync();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ExampleUser>>();
        var workflow = scope.ServiceProvider.GetRequiredService<AccountLinkWorkflow<ExampleUser, ExampleActivation, ExampleDb>>();
        var user = new ExampleUser { Id = Guid.NewGuid(), UserName = "one@example.invalid", Email = "one@example.invalid", DisplayName = "One" };
        var other = new ExampleUser { Id = Guid.NewGuid(), UserName = "two@example.invalid", Email = "two@example.invalid", DisplayName = "Two" };
        Assert.True((await users.CreateAsync(user)).Succeeded);
        Assert.True((await users.CreateAsync(other)).Succeeded);

        Assert.Equal(AccountLinkOutcomeKind.NotFound, (await workflow.BeginAsync(user, "missing", "example", _ => "/callback")).Kind);
        Assert.Empty(await workflow.GetStatusAsync(user, "missing"));
        Assert.Equal(AccountLinkOutcomeKind.InvalidAccount, (await workflow.BeginAsync(null, "library", "example", _ => "/callback")).Kind);
        var challenge = await workflow.BeginAsync(user, "library", "example", _ => "/callback");
        Assert.Equal(AccountLinkOutcomeKind.Challenge, challenge.Kind);
        Assert.Equal("ExampleAuth", challenge.AuthenticationScheme);
        Assert.Equal("library", challenge.ChallengeProperties!.Items[names.ModeId]);
        Assert.Equal("example", challenge.ChallengeProperties.Items[names.ProviderId]);
        var originalNonce = challenge.ChallengeProperties.Items[names.Nonce];
        Assert.False(string.IsNullOrWhiteSpace(originalNonce));
        Assert.Equal(originalNonce, await users.GetAuthenticationTokenAsync(user, names.LoginProvider, names.NonceName("example")));
        adapter.Callback = new(new("external-one", "Linked name"), challenge.ChallengeProperties);

        Assert.Equal(AccountLinkOutcomeKind.Rejected, (await workflow.CompleteAsync(other, "library", "example", new DefaultHttpContext())).Kind);
        Assert.Equal(AccountLinkOutcomeKind.Rejected, (await workflow.CompleteAsync(user, "museum", "example", new DefaultHttpContext())).Kind);
        challenge.ChallengeProperties.Items[names.Nonce] = "invalid";
        Assert.Equal(AccountLinkOutcomeKind.Rejected, (await workflow.CompleteAsync(user, "library", "example", new DefaultHttpContext())).Kind);
        challenge.ChallengeProperties.Items[names.Nonce] = originalNonce;
        Assert.Empty(await users.GetLoginsAsync(user));
        Assert.Empty(await db.Activations.ToListAsync());

        Assert.Equal(AccountLinkOutcomeKind.Completed, (await workflow.CompleteAsync(user, "library", "example", new DefaultHttpContext())).Kind);
        Assert.Null(await users.GetAuthenticationTokenAsync(user, names.LoginProvider, names.NonceName("example")));
        Assert.Equal(AccountLinkOutcomeKind.Rejected, (await workflow.CompleteAsync(user, "library", "example", new DefaultHttpContext())).Kind);
        Assert.Equal(5, adapter.CleanupCount);
        Assert.Equal("external-one", Assert.Single(await users.GetLoginsAsync(user)).ProviderKey);
        var library = Assert.Single(await workflow.GetStatusAsync(user, "library"));
        Assert.True(library.IsGloballyLinked);
        Assert.True(library.IsActiveForMode);
        Assert.Equal("Linked name", library.ExternalDisplayName);
        Assert.False(Assert.Single(await workflow.GetStatusAsync(user, "museum")).IsActiveForMode);

        // The same external identity may not be linked to another account.
        var otherChallenge = await workflow.BeginAsync(other, "museum", "example", _ => "/callback");
        adapter.Callback = new(new("external-one", null), otherChallenge.ChallengeProperties!);
        Assert.Equal(AccountLinkOutcomeKind.Rejected, (await workflow.CompleteAsync(other, "museum", "example", new DefaultHttpContext())).Kind);
        Assert.Empty(await users.GetLoginsAsync(other));
        Assert.Null(await users.GetAuthenticationTokenAsync(other, names.LoginProvider, names.NonceName("example")));

        // Reuse the global association rather than launching a new provider handshake.
        Assert.Equal(AccountLinkOutcomeKind.Completed, (await workflow.BeginAsync(user, "museum", "example", _ => "/callback")).Kind);
        Assert.Equal(2, await db.Activations.CountAsync());
        Assert.Equal(AccountLinkOutcomeKind.Completed, (await workflow.DisconnectAsync(user, "library", "example")).Kind);
        Assert.Single(await users.GetLoginsAsync(user));
        Assert.Equal("museum", (await db.Activations.SingleAsync()).ModeId);
        Assert.Equal(AccountLinkOutcomeKind.Completed, (await workflow.UnlinkAsync(user, "museum", "example")).Kind);
        Assert.Empty(await db.Activations.ToListAsync());
        Assert.Empty(await users.GetLoginsAsync(user));
        Assert.Null(await users.GetAuthenticationTokenAsync(user, "example", names.ExternalDisplayName));
    }

    [Fact]
    public async Task DeletionProtectsOwnersAndFinalAdministratorAndClearsOptionalLinks()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ExampleDb>(options => options.UseSqlite(connection));
        services.AddIdentity<ExampleUser, IdentityRole<Guid>>().AddEntityFrameworkStores<ExampleDb>();
        services.AddFrameworkAccountDeletion<ExampleUser, ExampleDb>();
        services.AddAccountLinkWorkflow<ExampleUser, ExampleActivation, ExampleDb>();
        await using var container = services.BuildServiceProvider();
        await using var scope = container.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExampleDb>();
        await db.Database.EnsureCreatedAsync();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ExampleUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var deletion = scope.ServiceProvider.GetRequiredService<FrameworkAccountDeletionService<ExampleUser, ExampleDb>>();
        const string password = "Correct-password-123!";
        var administrator = new ExampleUser { Id = Guid.NewGuid(), UserName = "admin@example.invalid", Email = "admin@example.invalid", DisplayName = "Admin" };
        var owner = new ExampleUser { Id = Guid.NewGuid(), UserName = "owner@example.invalid", Email = "owner@example.invalid", DisplayName = "Owner" };
        var member = new ExampleUser { Id = Guid.NewGuid(), UserName = "member@example.invalid", Email = "member@example.invalid", DisplayName = "Member",
            PhoneNumber = "5550100", EmailConfirmed = true, PhoneNumberConfirmed = true };
        foreach (var account in new[] { administrator, owner, member })
            Assert.True((await users.CreateAsync(account, password)).Succeeded);
        Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(FrameworkAccountRoles.Admin))).Succeeded);
        Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(FrameworkAccountRoles.Owner))).Succeeded);
        Assert.True((await users.AddToRoleAsync(administrator, FrameworkAccountRoles.Admin)).Succeeded);
        Assert.Equal(AccountDeletionOutcomeKind.InvalidPassword, (await deletion.DeleteAsync(member, "not-the-password")).Kind);
        Assert.Contains("final active administrator", (await deletion.DeleteAsync(administrator, password)).Message!);
        Assert.True((await users.AddToRoleAsync(owner, FrameworkAccountRoles.Owner)).Succeeded);
        Assert.Contains("Owner accounts", (await deletion.DeleteAsync(owner, password)).Message!);
        Assert.Equal(AccountDeletionOutcomeKind.Completed, (await deletion.DeleteAsync(administrator, password)).Kind);

        Assert.True((await users.AddLoginAsync(member, new UserLoginInfo("example", "external-member", "Example"))).Succeeded);
        Assert.True((await users.SetAuthenticationTokenAsync(member, "retired-provider", "nonce:retired", "sensitive-token")).Succeeded);
        db.Activations.Add(new ExampleActivation { UserId = member.Id, ModeId = "library", ProviderId = "example", ResourceId = "resource" });
        await db.SaveChangesAsync();
        var memberId = member.Id;
        var previousStamp = member.SecurityStamp;

        Assert.Equal(AccountDeletionOutcomeKind.Forbidden, (await deletion.DeleteAdministrativelyAsync(member, owner)).Kind);
        Assert.Equal(AccountDeletionOutcomeKind.Forbidden, (await deletion.DeleteAdministrativelyAsync(member, member)).Kind);
        Assert.Equal(AccountDeletionOutcomeKind.Forbidden, (await deletion.DeleteAdministrativelyAsync(owner, owner)).Kind);
        // Admin deletion must perform the same cleanup as self-service.
        Assert.Equal(AccountDeletionOutcomeKind.Completed, (await deletion.DeleteAdministrativelyAsync(owner, member)).Kind);
        db.ChangeTracker.Clear();
        var tombstone = await users.FindByIdAsync(memberId.ToString());
        Assert.NotNull(tombstone);
        Assert.NotNull(tombstone.DeletedAt);
        Assert.Equal($"deleted-{memberId:N}@deleted.invalid", tombstone.Email);
        Assert.Equal("Deleted account", tombstone.DisplayName);
        Assert.Null(tombstone.PhoneNumber);
        Assert.Null(tombstone.PasswordHash);
        Assert.False(tombstone.EmailConfirmed);
        Assert.NotEqual(previousStamp, tombstone.SecurityStamp);
        Assert.Empty(await users.GetLoginsAsync(tombstone));
        Assert.Empty(await db.UserTokens.Where(t => t.UserId == memberId).ToListAsync());
        Assert.Empty(await db.Activations.Where(a => a.UserId == memberId).ToListAsync());
        Assert.Null(await users.FindByEmailAsync("member@example.invalid"));
        Assert.True((await users.CreateAsync(new ExampleUser { Id = Guid.NewGuid(), UserName = "member@example.invalid", Email = "member@example.invalid", DisplayName = "New Member" }, password)).Succeeded);
        Assert.Equal(AccountDeletionOutcomeKind.InvalidAccount, (await deletion.DeleteAsync(tombstone, password)).Kind);
    }

    private sealed class ExampleProvider(AccountLinkWireNames names) : IAccountLinkProvider
    {
        public AccountLinkProviderDescriptor Descriptor { get; } = new("example", "Example", "ExampleAuth", AccountLinkProtocol.OAuth);
        public AccountLinkAuthenticationResult? Callback { get; set; }
        public int CleanupCount { get; private set; }

        public AuthenticationProperties CreateChallengeProperties(Guid userId, string nonce, string callbackPath)
        {
            var properties = new AuthenticationProperties { RedirectUri = callbackPath };
            properties.Items[names.UserId] = userId.ToString("D");
            properties.Items[names.Nonce] = nonce;
            return properties;
        }
        public Task<AccountLinkAuthenticationResult?> AuthenticateAsync(HttpContext context) => Task.FromResult(Callback);
        public Task CleanupAsync(HttpContext context) { CleanupCount++; return Task.CompletedTask; }
    }

    private sealed class ExampleConnections : IModeExternalConnectionRegistry
    {
        public IReadOnlyList<ModeExternalConnection> All { get; } =
        [
            new("library", "example", "first-resource"),
            new("museum", "example", "second-resource")
        ];
        public IReadOnlyList<ModeExternalConnection> GetForMode(string modeId) => All.Where(c => c.ModeId == modeId).ToList();
        public bool TryGet(string modeId, string providerId, out ModeExternalConnection? connection)
        {
            connection = All.FirstOrDefault(c => c.ModeId == modeId && c.ProviderId == providerId);
            return connection is not null;
        }
    }

    private enum ExampleKind { Human, Service }
    private sealed class ExampleUser : IdentityUser<Guid>, IFrameworkManagedAccount
    {
        public ExampleKind Kind { get; set; }
        public bool IsInteractiveAccount => Kind == ExampleKind.Human;
        public DateTimeOffset? DeletedAt { get; set; }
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
