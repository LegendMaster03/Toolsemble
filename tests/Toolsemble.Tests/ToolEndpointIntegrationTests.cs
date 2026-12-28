using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Toolsemble.Core.Modes;
using Toolsemble.Identity;
using Toolsemble.Tools;
using Toolsemble.Tools.Hosting;

namespace Toolsemble.Tests;

public sealed class ToolEndpointIntegrationTests
{
    [Fact]
    public async Task IndependentHostRegistersRoutesWithoutProductControllersOrImplicitServiceExposure()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        var roles = new FrameworkRoleHierarchy([new SiteModeDefinition("museum", "Museum", "Museum", "museum")]);
        builder.Services.AddControllers().AddToolsembleToolEndpoints();
        builder.Services.AddAuthentication();
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton(roles);
        builder.Services.AddSingleton(new FrameworkToolAccessPolicy(roles));
        builder.Services.AddSingleton<IToolRequestModeResolver, MuseumMode>();
        var application = new ToolRegistration
        {
            Key = "exhibit", Slug = "exhibit", DisplayName = "Exhibit", Enabled = true,
            AllowAnonymous = true, Modes = ["museum"], IntegrationType = ToolIntegrationType.EmbeddedModule,
            UpstreamBaseUrl = "http://localhost:8080", FrontendEntryPoint = "/app.js"
        };
        var service = new ToolRegistration
        {
            Key = "internal", Kind = ToolKind.Service, Slug = null, DisplayName = "Internal", Enabled = true,
            Modes = ["museum"], UpstreamBaseUrl = "http://localhost:8081"
        };
        builder.Services.AddSingleton<IToolRegistry>(new Registry(application, service));
        builder.Services.AddSingleton<IToolUpstreamPolicy, ToolUpstreamPolicy>();
        builder.Services.AddSingleton<IToolProxyService, FrameworkToolProxyService>();
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseMiddleware<ToolApplicationAccessMiddleware>();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        using var client = app.GetTestClient();

        using var bootstrap = await client.GetAsync("/tool-host/exhibit/context");
        Assert.Equal(HttpStatusCode.OK, bootstrap.StatusCode);
        using var json = JsonDocument.Parse(await bootstrap.Content.ReadAsStringAsync());
        Assert.Equal("museum", json.RootElement.GetProperty("siteMode").GetString());
        Assert.Equal("exhibit", json.RootElement.GetProperty("toolSlug").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/tool-host/registrations/internal/api/upstream")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/tool-host/exhibit/api/campaigns")).StatusCode);

        application.ReleaseAudience = ToolReleaseAudience.Testing;
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/tool-host/exhibit/context")).StatusCode);

        var tickets = app.Services.GetRequiredService<IToolTicketService<FrameworkToolAuthenticationContext>>();
        var ticket = tickets.Issue(new FrameworkToolAuthenticationContext
        {
            ToolKey = "internal",
            SiteMode = "museum",
            User = new ToolHostUserContext { Id = Guid.NewGuid().ToString(), DisplayName = "Visitor" }
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/tool-host/registrations/internal/api/introspect");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ticket);
        using var introspection = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, introspection.StatusCode);
        using var retry = new HttpRequestMessage(HttpMethod.Post, "/tool-host/registrations/internal/api/introspect");
        retry.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ticket);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(retry)).StatusCode);
    }

    private sealed class MuseumMode : IToolRequestModeResolver
    {
        public string ResolveMode(HttpContext context) => "museum";
    }

    private sealed class Registry(params ToolRegistration[] tools) : IToolRegistry
    {
        public Task<IReadOnlyList<ToolRegistration>> GetAllAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ToolRegistration>>(tools);
        public Task<ToolRegistration?> GetByKeyAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult(tools.FirstOrDefault(t => t.Key == key));
        public Task<ToolRegistration?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default) => Task.FromResult(tools.FirstOrDefault(t => t.Slug == slug));
        public Task<ToolRegistration?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(tools.FirstOrDefault(t => t.Id == id));
        public Task SaveAsync(ToolRegistration registration, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
