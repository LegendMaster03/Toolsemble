using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Toolsemble.Content;
using Toolsemble.Core.Modes;
using Toolsemble.Core.Plugins;
using Toolsemble.Tools;

namespace Toolsemble.Tests;

public sealed class FrameworkTests
{
    [Fact]
    public void IndependentModesRegisterWithoutNamedSiteTypes()
    {
        var museum = new SiteModeDefinition("museum", "Museum", "Museum", "museum");
        var library = new SiteModeDefinition("library", "Library", "Library", "library");
        var registry = new SiteModeRegistry([museum, library]);
        Assert.Same(museum, registry.GetById("museum"));
        Assert.False(registry.TryGetById("missing", out _));
        Assert.Throws<InvalidOperationException>(() => new SiteModeRegistry([museum, museum]));
        Assert.Throws<InvalidOperationException>(() => new SiteModeRegistry([]));
    }

    [Fact]
    public void MissingPluginDependencyIsRejectedBeforeRegistration()
    {
        var services = new ServiceCollection();
        Assert.Throws<InvalidOperationException>(() =>
            services.AddSitePlugins([new ExamplePlugin("reports", ["missing"])]));
        Assert.Empty(services);
    }

    [Fact]
    public void PluginsRegisterIndependentlyOfSiteModes()
    {
        var services = new ServiceCollection();
        services.AddSitePlugins([new ExamplePlugin("reports", [])]);
        using var provider = services.BuildServiceProvider();
        Assert.True(provider.GetRequiredService<ISitePluginCatalog>().TryGetById("reports", out _));
    }

    [Fact]
    public void ContentRenderingRejectsAuthoredExecutableMarkup()
    {
        var renderer = new ContentBodyRenderer([]);
        var html = renderer.Render("markdown", "<script>alert(1)</script>\n\n[link](javascript:alert(1))");
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href=\"javascript:", html, StringComparison.OrdinalIgnoreCase);
        Assert.False(PassiveSvgValidator.IsValid(System.Text.Encoding.UTF8.GetBytes(
            """<svg xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script></svg>""")));
    }

    [Fact]
    public void ToolPolicyPreservesContractAndUpstreamValidation()
    {
        var tool = new ToolRegistration { Slug = "reports", UpstreamBaseUrl = "http://reports/" };
        Assert.True(ToolIntegrationContractPolicy.IsSupported(tool));
        tool.IntegrationContractVersion = -1;
        Assert.False(ToolIntegrationContractPolicy.IsSupported(tool));
        var policy = new ToolUpstreamPolicy(new ConfigurationBuilder().Build());
        Assert.True(policy.TryBuild(tool, "/health", new QueryString("?ready=true"), out var target, out _));
        Assert.Equal("http://reports/health?ready=true", target!.AbsoluteUri);
        Assert.False(policy.TryBuild(tool, "/%252e%252e/private", QueryString.Empty, out _, out _));
        Assert.False(policy.IsAllowed("http://192.0.2.1", out _));
    }

    private sealed class ExamplePlugin(string id, IReadOnlyList<string> dependencies) : ISitePlugin
    {
        public SitePluginManifest Manifest { get; } = new(id, id, "1.0") { Dependencies = dependencies };
        public void RegisterServices(IServiceCollection services) { }
    }
}
