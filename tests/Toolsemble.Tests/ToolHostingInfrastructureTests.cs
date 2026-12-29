using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Toolsemble.Core.Modes;
using Toolsemble.Identity;
using Toolsemble.Tools;
using Toolsemble.Tools.Hosting;

namespace Toolsemble.Tests;

public sealed class ToolHostingInfrastructureTests
{
    [Fact]
    public void TicketStoresAreSingleUseAndIsolatedByPurposeAndRegistration()
    {
        var clock = new TestClock();
        var store = new ToolTicketStore<FrameworkToolAuthenticationContext>(clock);
        var otherStore = new ToolTicketStore<FrameworkToolAuthenticationContext>(clock);
        var context = Context("example");
        var token = store.Issue(context);
        Assert.False(otherStore.TryRedeem("example", token, out _));
        Assert.False(store.TryRedeem("other", token, out _));
        Assert.False(store.TryRedeem("example", token, out _));
        token = store.Issue(context);
        Assert.True(store.TryRedeem("example", token, out var found));
        Assert.Same(context, found);
        Assert.False(store.TryRedeem("example", token, out _));
        token = store.Issue(context);
        clock.Now += TimeSpan.FromSeconds(31);
        Assert.False(store.TryRedeem("example", token, out _));
    }

    [Fact]
    public void DelegationHasIndependentBoundedUsesAndExpiry()
    {
        var clock = new TestClock();
        var service = new FrameworkToolDelegationCapabilityService<FrameworkToolAuthenticationContext>(clock);
        var token = service.Issue("example", Context("example"));
        Assert.StartsWith("toolsemble_td_v1_", token);
        Assert.False(service.TryUse("other", token, out _));
        for (var i = 0; i < FrameworkToolDelegationCapabilityService<FrameworkToolAuthenticationContext>.MaximumUses; i++)
            Assert.True(service.TryUse("example", token, out _));
        Assert.False(service.TryUse("example", token, out _));
        token = service.Issue("example", Context("example"));
        clock.Now += TimeSpan.FromSeconds(31);
        Assert.False(service.TryUse("example", token, out _));
    }

    [Fact]
    public async Task AuthorizationUsesExplicitModeAndRechecksDestinationAudience()
    {
        var roles = new ScopedRolePolicy();
        var hierarchy = new FrameworkRoleHierarchy([new SiteModeDefinition("museum", "Museum", "Museum", "museum")], roles);
        var policy = new FrameworkToolAccessPolicy(hierarchy);
        var source = Registration("source");
        var target = Registration("target");
        var factory = new FrameworkToolAuthenticationContextFactory(hierarchy, roles, policy, new Registry(source, target));
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())], "test"));
        var context = factory.Create(source, user, "museum")!;
        Assert.Empty(context.GlobalRoles);
        target.ReleaseAudience = ToolReleaseAudience.Testing;
        Assert.Null(await factory.CreateTargetScopedAsync(target, context, true));
        target.ReleaseAudience = ToolReleaseAudience.Public;
        target.Modes = [];
        Assert.Equal(ToolApplicationAccessDecision.Unavailable, policy.Evaluate(target, "museum", user));
        Assert.Null(await factory.CreateTargetScopedAsync(target, context, true));
        target.Modes = ["museum"];
        var delegated = await factory.CreateTargetScopedAsync(target, context, true);
        Assert.Equal("source", delegated!.DelegatedFromToolKey);
        Assert.Equal("target", delegated.RegistrationKey);
        Assert.Null(delegated.PrivateTunnelSourceToolKey);
    }

    [Fact]
    public async Task ConfiguredWireNamespaceFiltersForgedCapabilitiesAndInjectsOnlyTrustedTicket()
    {
        var headers = new ToolWireHeaders("X-Example-Tool-");
        using var handler = new CaptureHandler(headers);
        using var client = new HttpClient(handler);
        var proxy = new FrameworkToolProxyService(new FixedClientFactory(client),
            new ToolUpstreamPolicy(new ConfigurationBuilder().Build()), headers);
        var http = new DefaultHttpContext();
        http.Request.Method = "GET";
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("example.test");
        http.Request.Headers[headers.AuthenticationTicket] = "forged";
        http.Request.Headers[headers.DelegationPrefix + "Capability"] = "forged";
        http.Request.Headers[headers.ContextUrl] = "/forged";
        http.Response.Body = new MemoryStream();
        await proxy.ProxyAuthenticatedAsync(http, Registration("source"), "/api", "trusted", "/introspect");
        Assert.Equal("trusted", handler.Ticket);
        Assert.False(handler.HasDelegation);
        Assert.Equal("/tool-host/source/context", handler.ContextUrl);
        Assert.False(http.Response.Headers.ContainsKey(headers.AuthenticationTicket));
        Assert.Equal("no-store", http.Response.Headers.CacheControl.ToString());
    }

    private static ToolRegistration Registration(string key) => new()
    {
        Key = key, Slug = key, Enabled = true, Modes = ["museum"], UpstreamBaseUrl = "http://localhost:8080",
        IntegrationType = ToolIntegrationType.ProxiedApplication
    };

    private static FrameworkToolAuthenticationContext Context(string key) => new()
    {
        ToolKey = key, SiteMode = "museum", User = new ToolHostUserContext { Id = Guid.NewGuid().ToString(), DisplayName = "Example" }
    };

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FixedClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class CaptureHandler(ToolWireHeaders headers) : HttpMessageHandler
    {
        public string? Ticket { get; private set; }
        public string? ContextUrl { get; private set; }
        public bool HasDelegation { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Ticket = request.Headers.GetValues(headers.AuthenticationTicket).Single();
            ContextUrl = request.Headers.GetValues(headers.ContextUrl).Single();
            HasDelegation = request.Headers.Contains(headers.DelegationPrefix + "Capability");
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            response.Headers.Add(headers.AuthenticationTicket, "secret");
            return Task.FromResult(response);
        }
    }

    private sealed class Registry(params ToolRegistration[] tools) : IToolRegistry
    {
        public Task<IReadOnlyList<ToolRegistration>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ToolRegistration>>(tools);
        public Task<ToolRegistration?> GetByKeyAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(tools.FirstOrDefault(t => t.Key == key));
        public Task<ToolRegistration?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default) =>
            Task.FromResult(tools.FirstOrDefault(t => t.Slug == slug));
        public Task<ToolRegistration?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(tools.FirstOrDefault(t => t.Id == id));
        public Task SaveAsync(ToolRegistration registration, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
