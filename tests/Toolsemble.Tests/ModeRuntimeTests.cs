using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Toolsemble.Core.Hosting;
using Toolsemble.Core.Modes;
using Toolsemble.Core.Modes.Connections;

namespace Toolsemble.Tests;

public sealed class ModeRuntimeTests
{
    private static readonly SiteModeDefinition Museum = new("museum", "Museum", "Museum", "museum")
    {
        OwnedRoutePrefixes = ["/exhibitions"]
    };
    private static readonly SiteModeDefinition Library = new("library", "Library", "Library", "library")
    {
        OwnedRoutePrefixes = ["/catalogue"]
    };

    private readonly ModeHostingOptions _options = new(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SiteHosting:Modes:museum:CanonicalHost"] = "museum.example",
            ["SiteHosting:Modes:museum:Domains:0"] = "alias.example",
            ["SiteHosting:Modes:library:CanonicalHost"] = "library.example"
        }).Build());
    private readonly ModeRouteOwnership _routes = new("Example.Host", sharedAssetPackages: ["Toolsemble.Content"]);
    private readonly SiteModeRegistry _registry = new([Museum, Library]);

    [Fact]
    public void HostsAndExternalResourcesAreInstallationOwned()
    {
        Assert.Equal("museum", _options.ResolveModeId("www.alias.example"));
        Assert.Equal("museum", _options.ResolveModeId("museum.example"));
        Assert.Null(_options.ResolveModeId("unknown.example"));
        Assert.Null(new ModeHostingOptions().ResolveModeId("museum.example"));

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["ModeConnections:museum:catalogue:ResourceId"] = "resource-1" }).Build();
        var connections = new ConfigurationModeExternalConnectionRegistry(configuration, _registry);
        Assert.True(connections.TryGet("museum", "catalogue", out var connection));
        Assert.Equal("resource-1", connection!.ResourceId);
        Assert.False(connections.TryGet("library", "catalogue", out _));
    }

    [Fact]
    public void RoutesAndFrameworkAssetsAreModeIsolated()
    {
        Assert.True(_routes.IsAllowedInMode("/exhibitions/current", Museum));
        Assert.False(_routes.IsAllowedInMode("/exhibitions/current", Library));
        Assert.True(_routes.IsAllowedInMode("/site-modes/museum/banner.png", Museum));
        Assert.False(_routes.IsAllowedInMode("/site-modes/museum/banner.png", Library));
        Assert.True(_routes.IsAllowedInFrameworkFallback("/example.host.styles.css"));
        Assert.False(_routes.IsAllowedInFrameworkFallback("/other.styles.css"));
        Assert.True(_routes.IsAllowedInMode("/_content/Toolsemble.Content/js/content-editor.js", Museum));
        Assert.True(_routes.IsAllowedInFrameworkFallback("/_content/Toolsemble.Content/js/content-editor.js"));
        Assert.False(_routes.IsAllowedInMode("/_content/Other.Package/js/content-editor.js", Museum));
        Assert.False(new ModeRouteOwnership().IsAllowedInMode("/_content/Toolsemble.Content/js/content-editor.js", Museum));
    }

    [Fact]
    public void PublicHostIgnoresPreviewCookiesEvenWhenCallerHasEditorCapabilities()
    {
        var context = Request("museum.example", "/catalogue", "DevelopmentPreviewSiteMode=library; DevelopmentIncludeUnlistedArticles=true; DevelopmentEnabledContentSources=private");
        var result = Evaluator().Evaluate(context, false, true, _ => true);
        Assert.Equal(ModeRequestState.Normal, result.State);
        Assert.Same(Museum, result.ActiveMode);
        Assert.False(result.IsAllowedInRequest);
        Assert.False(result.IncludeUnlisted);
        Assert.False(result.HasContentSourceOverride);
        Assert.False(result.RouteRestrictionMismatch);
    }

    [Fact]
    public void TrustedPreviewSelectsModeButDeveloperAuthorityControlsDatabaseOverride()
    {
        var context = Request("localhost", "/exhibitions", "DevelopmentPreviewSiteMode=library; DevelopmentIncludeUnlistedArticles=true; DevelopmentEnabledContentSources=__none__");
        var evaluator = Evaluator();
        var editor = evaluator.Evaluate(context, true, false, _ => true);
        Assert.Equal(ModeRequestState.TrustedPreview, editor.State);
        Assert.Same(Library, editor.ActiveMode);
        Assert.True(editor.IncludeUnlisted);
        Assert.False(editor.HasContentSourceOverride);
        Assert.False(editor.IsAllowedInRequest);
        var developer = evaluator.Evaluate(context, true, true, _ => false);
        Assert.True(developer.HasContentSourceOverride);
        Assert.Empty(developer.EnabledContentSources);
        Assert.True(developer.RouteRestrictionMismatch);
        Assert.False(developer.IncludeUnlisted);
    }

    [Fact]
    public void TrustedCapabilityIsExplicitAndDoesNotTrustForwardedLoopback()
    {
        var context = Request("localhost", "/", "");
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");
        context.Connection.LocalPort = 8080;
        TrustedPreviewAccessPolicy.CaptureOriginalConnection(context);
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        Assert.False(new TrustedPreviewAccessPolicy().IsAuthorized(context, _options));

        context.Request.Headers[TrustedPreviewAccessPolicy.AppCapabilitiesHeader] = """{"example/cap/preview":[{}]}""";
        Assert.False(new TrustedPreviewAccessPolicy().IsAuthorized(context, _options));
        var trusted = new TrustedPreviewAccessPolicy("example/cap/preview", 8082);
        Assert.False(trusted.IsAuthorized(context, _options));
        context.Connection.LocalPort = 8082;
        Assert.True(trusted.IsAuthorized(context, _options));
        Assert.Throws<ArgumentException>(() => new TrustedPreviewAccessPolicy("example/cap/preview"));
    }

    [Fact]
    public void UnregisteredHostAndInvalidPreviewSelectionNeverSelectAnotherMode()
    {
        var evaluator = Evaluator();
        var fallback = evaluator.Evaluate(Request("unknown.example", "/", ""), false, false, _ => false);
        Assert.Equal(ModeRequestState.Fallback, fallback.State);
        Assert.Null(fallback.ActiveMode);
        var preview = evaluator.Evaluate(Request("localhost", "/", "DevelopmentPreviewSiteMode=missing"), true, false, _ => false);
        Assert.Equal(ModeRequestState.TrustedPreview, preview.State);
        Assert.Null(preview.ActiveMode);
    }

    private ModeRequestEvaluator<SiteModeDefinition> Evaluator() =>
        new(_options, _routes, id => _registry.TryGetById(id, out var mode) ? mode : null);

    private static DefaultHttpContext Request(string host, string path, string cookie)
    {
        var context = new DefaultHttpContext();
        context.Request.Host = new HostString(host);
        context.Request.Path = path;
        context.Request.Headers.Cookie = cookie;
        return context;
    }
}
