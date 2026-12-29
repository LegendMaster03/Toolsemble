using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Toolsemble.Core.Modes;
using Toolsemble.Identity;

namespace Toolsemble.Tests;

public sealed class IdentityPolicyTests
{
    private static readonly SiteModeDefinition[] Modes =
    [
        new("museum", "Museum", "Museum", "museum"),
        new("library", "Library", "Library", "library")
    ];

    [Fact]
    public void ConfigurableScopedRolesDoNotLeakToOtherModesOrUnknownScopes()
    {
        var policy = new ScopedRolePolicy([new("museum", "Curator")]);
        var hierarchy = new FrameworkRoleHierarchy(Modes, policy);
        var owner = Principal(FrameworkAccountRoles.Owner);
        var developer = Principal(FrameworkAccountRoles.Dev);
        var editor = Principal(FrameworkAccountRoles.GlobalEditor);

        Assert.True(hierarchy.PrincipalHasScopedRole(owner, "museum", "Curator"));
        Assert.False(hierarchy.PrincipalHasScopedRole(owner, "library", "Curator"));
        Assert.True(hierarchy.PrincipalHasScopedRole(developer, "library", FrameworkAccountRoles.Tester));
        Assert.False(hierarchy.PrincipalHasScopedRole(developer, "library", FrameworkAccountRoles.Editor));
        Assert.True(hierarchy.PrincipalHasScopedRole(editor, "museum", FrameworkAccountRoles.Editor));
        Assert.False(hierarchy.PrincipalHasScopedRole(editor, "unregistered", FrameworkAccountRoles.Editor));
        var mismatchedClaim = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(AccountClaimTypes.ScopedRole, "library:Curator")], "test"));
        Assert.False(hierarchy.PrincipalHasScopedRole(mismatchedClaim, "library", "Curator"));
        Assert.False(hierarchy.PrincipalHasGlobalRole(owner, "Curator"));
        Assert.Equal(["Editor", "Tester", "Curator"], policy.ForScope("museum"));
        Assert.Equal(["Editor", "Tester"], policy.ForScope("library"));
    }

    [Fact]
    public async Task PublicClaimsTransformationPreservesSafeAuthorityWithoutTrustedRoles()
    {
        var policy = new ScopedRolePolicy([new("museum", "Curator")]);
        var hierarchy = new FrameworkRoleHierarchy(Modes, policy);
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var original = Principal(FrameworkAccountRoles.Owner);
        var transformer = new PublicPrivilegeClaimsTransformation(accessor, _ => false,
            () => Modes.Select(mode => mode.Id), hierarchy, policy);

        var publicPrincipal = await transformer.TransformAsync(original);
        Assert.True(original.IsInRole(FrameworkAccountRoles.Owner));
        Assert.False(hierarchy.PrincipalHasGlobalRole(publicPrincipal, FrameworkAccountRoles.Owner));
        Assert.False(hierarchy.PrincipalHasGlobalRole(publicPrincipal, FrameworkAccountRoles.Admin));
        Assert.False(hierarchy.PrincipalHasGlobalRole(publicPrincipal, FrameworkAccountRoles.Dev));
        Assert.True(hierarchy.PrincipalHasGlobalRole(publicPrincipal, FrameworkAccountRoles.GlobalEditor));
        Assert.True(hierarchy.PrincipalHasScopedRole(publicPrincipal, "museum", "Curator"));
        Assert.True(hierarchy.PrincipalHasScopedRole(publicPrincipal, "library", FrameworkAccountRoles.Tester));
        Assert.False(hierarchy.PrincipalHasScopedRole(publicPrincipal, "library", "Curator"));
        var again = await transformer.TransformAsync(publicPrincipal);
        Assert.Equal(publicPrincipal.Claims.Count(), again.Claims.Count());

        var trusted = new PublicPrivilegeClaimsTransformation(accessor, _ => true,
            () => Modes.Select(mode => mode.Id), hierarchy, policy);
        Assert.Same(original, await trusted.TransformAsync(original));
    }

    [Fact]
    public void SyntheticAuthorizationRequiresTrustAndDoesNotGrantOtherModeAccess()
    {
        var hierarchy = new FrameworkRoleHierarchy(Modes);
        var scopedEditor = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(AccountClaimTypes.ScopedRole, "museum:Editor")], "test"));
        Assert.False(ScopedRoleAuthorization.HasRole(scopedEditor, new("museum", true, false), FrameworkAccountRoles.Editor, hierarchy));
        Assert.True(ScopedRoleAuthorization.HasRole(scopedEditor, new("museum", true, true), FrameworkAccountRoles.Editor, hierarchy));
        Assert.False(ScopedRoleAuthorization.HasRole(scopedEditor, new("library", true, true), FrameworkAccountRoles.Editor, hierarchy));
        Assert.False(ScopedRoleAuthorization.HasRole(scopedEditor, new(null, true, true), FrameworkAccountRoles.Editor, hierarchy));
        Assert.True(ScopedRoleAuthorization.HasRole(Principal(FrameworkAccountRoles.GlobalEditor),
            new(null, true, true), FrameworkAccountRoles.Editor, hierarchy));
    }

    [Fact]
    public void DatabaseResolverUsesInstallationDefaultsInsteadOfProductIdentifiers()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["IdentityStorage:Password"] = "test-only-password" }).Build();
        var connection = new Npgsql.NpgsqlConnectionStringBuilder(
            ConfiguredIdentityConnectionResolver.Resolve(configuration,
                defaults: new("example_accounts", "example_user", "ExampleHost")));
        Assert.Equal("example_accounts", connection.Database);
        Assert.Equal("example_user", connection.Username);
        Assert.Equal("ExampleHost", connection.ApplicationName);
        var defaultConnection = new Npgsql.NpgsqlConnectionStringBuilder(
            ConfiguredIdentityConnectionResolver.Resolve(configuration));
        var settings = new IdentityStorageOptions();
        Assert.Equal(settings.Database, defaultConnection.Database);
        Assert.Equal(settings.Username, defaultConnection.Username);
    }

    private static ClaimsPrincipal Principal(string role) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test"));
}
