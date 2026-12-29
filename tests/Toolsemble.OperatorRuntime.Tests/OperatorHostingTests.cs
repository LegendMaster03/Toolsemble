using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Toolsemble.OperatorRuntime.Browser;
using Toolsemble.OperatorRuntime.Configuration;

namespace Toolsemble.OperatorRuntime.Tests;

public sealed class OperatorHostingTests
{
    [Fact]
    public async Task OptionalHostRunsAuthenticatedBrowserApiAndReadiness()
    {
        await using var site = await FakeSite.StartAsync();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddToolsembleOperatorRuntime(new OperatorRuntimeOptions
        {
            SiteUri = site.SiteUri,
            OperatorToken = site.OperatorToken,
            RuntimeApiToken = "isolated-runtime-test",
            Headless = true,
            BrowserTimeout = TimeSpan.FromSeconds(10)
        });

        await using var app = builder.Build();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = app.Lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        var run = app.RunToolsembleOperatorRuntimeAsync();
        try
        {
            await Task.WhenAny(started.Task, run).WaitAsync(TimeSpan.FromSeconds(60));
            if (run.IsCompleted)
                await run;
            var server = app.Services.GetRequiredService<IServer>();
            var address = server.Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            using var ready = await client.GetAsync("/health/ready");
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
            using var unauthorized = await client.GetAsync("/api/v1/browser/status");
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "isolated-runtime-test");
            var status = await client.GetFromJsonAsync<BrowserStatus>("/api/v1/browser/status");
            Assert.NotNull(status);
            Assert.True(status.AuthenticatedSessionAvailable);
            Assert.Equal(site.TestUserId, status.OperatorUserId);
        }
        finally
        {
            app.Lifetime.StopApplication();
            await run.WaitAsync(TimeSpan.FromSeconds(30));
        }
    }
}
