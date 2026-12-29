using Toolsemble.OperatorRuntime.Browser;
using Toolsemble.OperatorRuntime.Configuration;
using Toolsemble.OperatorRuntime.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Toolsemble.OperatorRuntime.Tests;

public sealed class ConfigurationAndSecurityTests
{
    [Fact]
    public void MissingSiteUrlIsRejected()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["TOOLSEMBLE_OPERATOR_TOKEN"] = "operator-secret",
            ["TOOLSEMBLE_RUNTIME_API_TOKEN"] = "runtime-secret"
        });

        var exception = Assert.Throws<OptionsValidationException>(
            () => OperatorRuntimeOptions.FromConfiguration(configuration, smokeMode: false));
        Assert.Contains("TOOLSEMBLE_SITE_URL", exception.Message);
    }

    [Fact]
    public void MissingOperatorCredentialIsRejected()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["TOOLSEMBLE_SITE_URL"] = "https://example.test",
            ["TOOLSEMBLE_RUNTIME_API_TOKEN"] = "runtime-secret"
        });

        var exception = Assert.Throws<OptionsValidationException>(
            () => OperatorRuntimeOptions.FromConfiguration(configuration, smokeMode: false));
        Assert.Contains("TOOLSEMBLE_OPERATOR_TOKEN", exception.Message);
    }

    [Fact]
    public void ReusingTheSiteCredentialForRuntimeControlIsRejected()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["TOOLSEMBLE_SITE_URL"] = "https://example.test",
            ["TOOLSEMBLE_OPERATOR_TOKEN"] = "shared-secret",
            ["TOOLSEMBLE_RUNTIME_API_TOKEN"] = "shared-secret"
        });
        Assert.Throws<OptionsValidationException>(() =>
            OperatorRuntimeOptions.FromConfiguration(configuration, smokeMode: false));
    }

    [Fact]
    public void InstallationCanUseItsOwnConfigurationPrefix()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["INSTALLATION_SITE_URL"] = "https://example.test",
            ["INSTALLATION_OPERATOR_TOKEN"] = "operator-secret",
            ["INSTALLATION_RUNTIME_API_TOKEN"] = "runtime-secret",
            ["INSTALLATION_BROWSER_HEADLESS"] = "false",
            ["INSTALLATION_BROWSER_TIMEOUT_SECONDS"] = "15"
        });

        var options = OperatorRuntimeOptions.FromConfiguration(configuration, smokeMode: false, prefix: "INSTALLATION_");
        Assert.Equal(new Uri("https://example.test/"), options.SiteUri);
        Assert.Equal("operator-secret", options.OperatorToken);
        Assert.Equal("runtime-secret", options.RuntimeApiToken);
        Assert.False(options.Headless);
        Assert.Equal(TimeSpan.FromSeconds(15), options.BrowserTimeout);
    }

    [Theory]
    [InlineData("/api/v1/browser/status")]
    [InlineData("/mcp")]
    [InlineData("/mcp/")]
    [InlineData("/MCP")]
    [InlineData("/API/V1/browser/status")]
    public async Task RuntimeControlSurfacesAreNotAnonymous(string path)
    {
        var options = new OperatorRuntimeOptions
        {
            SiteUri = new Uri("https://example.test/"),
            OperatorToken = "operator-secret",
            RuntimeApiToken = "separate-runtime-secret"
        };
        var called = false;
        var middleware = new RuntimeApiAuthenticationMiddleware(
            _ =>
            {
                called = true;
                return Task.CompletedTask;
            },
            options);

        var anonymous = new DefaultHttpContext();
        anonymous.Request.Path = path;
        anonymous.Response.Body = new MemoryStream();
        await middleware.InvokeAsync(anonymous);
        Assert.Equal(StatusCodes.Status401Unauthorized, anonymous.Response.StatusCode);
        Assert.False(called);

        var responseBody = new StreamReader(anonymous.Response.Body);
        anonymous.Response.Body.Position = 0;
        var unauthorizedText = await responseBody.ReadToEndAsync();
        Assert.DoesNotContain(options.RuntimeApiToken!, unauthorizedText, StringComparison.Ordinal);
        Assert.DoesNotContain(options.OperatorToken, unauthorizedText, StringComparison.Ordinal);

        var authorized = new DefaultHttpContext();
        authorized.Request.Path = path;
        authorized.Request.Headers.Authorization = "Bearer separate-runtime-secret";
        authorized.Response.Body = new MemoryStream();
        await middleware.InvokeAsync(authorized);
        Assert.True(called);
    }

    [Fact]
    public void ForeignNavigationOriginIsRejected()
    {
        var options = new OperatorRuntimeOptions
        {
            SiteUri = new Uri("https://example.test/"),
            OperatorToken = "operator-secret",
            RuntimeApiToken = "runtime-secret"
        };
        var policy = new NavigationPolicy(options);

        Assert.Equal(
            "https://example.test/tools/example-tool",
            policy.Resolve("/tools/example-tool").AbsoluteUri);
        Assert.Throws<InvalidOperationException>(() => policy.Resolve("https://example.com/"));
        Assert.Throws<InvalidOperationException>(() => policy.Resolve("//example.com/path"));
        Assert.Throws<InvalidOperationException>(() => policy.Resolve("https://example.test@example.com/"));
    }

    [Fact]
    public async Task OperationGateSerializesConcurrentCommands()
    {
        var gate = new BrowserOperationGate();
        var active = 0;
        var maximum = 0;

        var tasks = Enumerable.Range(0, 12).Select(_ =>
            gate.RunAsync(async () =>
            {
                var current = Interlocked.Increment(ref active);
                maximum = Math.Max(maximum, current);
                await Task.Delay(15);
                Interlocked.Decrement(ref active);
                return true;
            }));

        await Task.WhenAll(tasks);
        Assert.Equal(1, maximum);
    }

    [Fact]
    public void DiagnosticBufferIsBounded()
    {
        var buffer = new BoundedBuffer<int>(100);
        for (var i = 0; i < 150; i++)
        {
            buffer.Add(i);
        }

        var snapshot = buffer.Snapshot();
        Assert.Equal(100, snapshot.Count);
        Assert.Equal(50, snapshot[0]);
        Assert.Equal(149, snapshot[^1]);
    }

    private static IConfiguration BuildConfiguration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
}
