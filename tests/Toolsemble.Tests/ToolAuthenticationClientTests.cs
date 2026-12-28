using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Toolsemble.Tools;

namespace Toolsemble.Tests;

public sealed class ToolAuthenticationClientTests
{
    private const string Key = "rules-service";
    private const string Slug = "rules";
    private static readonly Uri Host = new("http://tool-host:8080/");
    private static readonly ToolAuthenticationClientOptions Options = new(Host, Key, Slug);
    private static readonly ToolWireHeaders Headers = new();
    private const string ValidContext = """
        {"contractVersion":1,"toolKey":"rules-service","toolSlug":"rules","siteMode":"example",
         "user":{"id":"person-1","displayName":"Example"},"globalRoles":[],"scopedRoles":["Editor"],
         "domainGrant":"campaign-1"}
        """;

    [Fact]
    public async Task RedeemsThroughConfiguredHostAndCoalescesOnlyTheSameRequest()
    {
        using var factory = new CaptureClientFactory(_ => Response(HttpStatusCode.OK, ValidContext));
        var client = new ToolAuthenticationClient<ExtendedContext>(factory, Options);
        var request = Request();
        request.Headers["Cookie"] = "not-for-host";
        request.Headers["Authorization"] = "Bearer browser-credential";
        var results = await Task.WhenAll(client.AuthenticateAsync(request), client.AuthenticateAsync(request));

        var captured = Assert.Single(factory.Requests);
        Assert.Equal("POST", captured.Method);
        Assert.Equal("http://tool-host:8080/tool-host/rules/api/introspect", captured.Uri);
        Assert.Equal("Bearer test-ticket", captured.Authorization);
        Assert.False(captured.HasCookie);
        Assert.All(results, result => Assert.Equal(ToolAuthenticationStatus.Authenticated, result.Status));
        Assert.Same(results[0].Context, results[1].Context);
        Assert.Equal(Key, results[0].Context!.RegistrationKey);
        Assert.Equal("campaign-1", results[0].Context!.DomainGrant);

        await client.AuthenticateAsync(Request());
        Assert.Equal(2, factory.Requests.Count);
    }

    [Fact]
    public async Task MissingTicketIsAnonymousButAnIncompleteOrAmbiguousPairIsRejected()
    {
        using var factory = new CaptureClientFactory(_ => throw new InvalidOperationException("Unexpected request"));
        var client = new ToolAuthenticationClient<FrameworkToolAuthenticationContext>(factory, Options);
        var noHeaders = new DefaultHttpContext().Request;
        noHeaders.Headers["X-User-Id"] = "forged";
        Assert.Equal(ToolAuthenticationStatus.NoTicket, (await client.AuthenticateAsync(noHeaders)).Status);

        var incomplete = Request();
        incomplete.Headers.Remove(Headers.AuthenticationIntrospectionPath);
        Assert.Equal(ToolAuthenticationStatus.Rejected, (await client.AuthenticateAsync(incomplete)).Status);
        var duplicate = Request();
        duplicate.Headers[Headers.AuthenticationTicket] = new[] { "test-ticket", "second" };
        Assert.Equal(ToolAuthenticationStatus.Rejected, (await client.AuthenticateAsync(duplicate)).Status);
        Assert.Empty(factory.Requests);
    }

    [Theory]
    [InlineData("https://external.example/tool-host/rules/api/introspect")]
    [InlineData("//external.example/tool-host/rules/api/introspect")]
    [InlineData("/tool-host/other/api/introspect")]
    [InlineData("/tool-host/rules/../other/api/introspect")]
    [InlineData("/tool-host/rules/api/introspect?redirect=elsewhere")]
    public async Task CallerCannotSelectAHostOrAnotherToolRoute(string path)
    {
        using var factory = new CaptureClientFactory(_ => throw new InvalidOperationException("Unexpected request"));
        var client = new ToolAuthenticationClient<FrameworkToolAuthenticationContext>(factory, Options);
        var request = Request();
        request.Headers[Headers.AuthenticationIntrospectionPath] = path;
        Assert.Equal(ToolAuthenticationStatus.Rejected, (await client.AuthenticateAsync(request)).Status);
        Assert.Empty(factory.Requests);
    }

    [Fact]
    public async Task StableKeyRouteAndConfiguredWireNamespaceAreSupported()
    {
        var options = Options with { HeaderPrefix = "X-Example-Tool-", PublicSlug = null };
        var custom = new ToolWireHeaders(options.HeaderPrefix);
        using var factory = new CaptureClientFactory(_ => Response(HttpStatusCode.OK, ValidContext));
        var client = new ToolAuthenticationClient<FrameworkToolAuthenticationContext>(factory, options);
        var request = new DefaultHttpContext().Request;
        request.Headers[custom.AuthenticationTicket] = "test-ticket";
        request.Headers[custom.AuthenticationIntrospectionPath] = $"/tool-host/registrations/{Key}/api/introspect";

        Assert.Equal(ToolAuthenticationStatus.Authenticated, (await client.AuthenticateAsync(request)).Status);
        Assert.Equal("http://tool-host:8080/tool-host/registrations/rules-service/api/introspect",
            Assert.Single(factory.Requests).Uri);
    }

    [Theory]
    [InlineData(401, ToolAuthenticationStatus.Rejected)]
    [InlineData(403, ToolAuthenticationStatus.Rejected)]
    [InlineData(404, ToolAuthenticationStatus.Rejected)]
    [InlineData(302, ToolAuthenticationStatus.HostUnavailable)]
    [InlineData(500, ToolAuthenticationStatus.HostUnavailable)]
    public async Task HostDenialAndFailureDoNotBecomeAnonymous(int status, ToolAuthenticationStatus expected)
    {
        using var factory = new CaptureClientFactory(_ => Response((HttpStatusCode)status, ValidContext));
        var result = await new ToolAuthenticationClient<FrameworkToolAuthenticationContext>(factory, Options)
            .AuthenticateAsync(Request());
        Assert.Equal(expected, result.Status);
        Assert.Null(result.Context);
    }

    [Fact]
    public async Task RejectsWrongScopeMalformedAndUnsupportedContext()
    {
        foreach (var body in new[]
        {
            ValidContext.Replace("rules-service", "different-service", StringComparison.Ordinal),
            ValidContext.Replace("\"contractVersion\":1,", string.Empty, StringComparison.Ordinal),
            ValidContext.Replace("\"contractVersion\":1", "\"contractVersion\":2", StringComparison.Ordinal),
            ValidContext.Replace("person-1", "", StringComparison.Ordinal),
            "{ malformed json"
        })
        {
            using var factory = new CaptureClientFactory(_ => Response(HttpStatusCode.OK, body));
            var result = await new ToolAuthenticationClient<FrameworkToolAuthenticationContext>(factory, Options)
                .AuthenticateAsync(Request());
            Assert.Equal(ToolAuthenticationStatus.Rejected, result.Status);
            Assert.Null(result.Context);
        }
    }

    [Fact]
    public async Task OversizedHostResponseFailsClosed()
    {
        using var factory = new CaptureClientFactory(_ => Response(HttpStatusCode.OK, ValidContext));
        var options = Options with { MaximumResponseBytes = 10 };
        var result = await new ToolAuthenticationClient<FrameworkToolAuthenticationContext>(factory, options)
            .AuthenticateAsync(Request());
        Assert.Equal(ToolAuthenticationStatus.HostUnavailable, result.Status);
        Assert.Null(result.Context);
    }

    [Fact]
    public async Task UnknownLengthHostResponseIsAlsoBounded()
    {
        using var factory = new CaptureClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new UnboundedLengthContent(ValidContext)
        });
        var result = await new ToolAuthenticationClient<FrameworkToolAuthenticationContext>(
            factory, Options with { MaximumResponseBytes = 10 }).AuthenticateAsync(Request());
        Assert.Equal(ToolAuthenticationStatus.HostUnavailable, result.Status);
        Assert.Null(result.Context);
    }

    [Fact]
    public async Task TransportFailureDoesNotBecomeAnonymous()
    {
        using var factory = new CaptureClientFactory(_ => throw new HttpRequestException("Fixture unavailable"));
        var result = await new ToolAuthenticationClient<FrameworkToolAuthenticationContext>(factory, Options)
            .AuthenticateAsync(Request());
        Assert.Equal(ToolAuthenticationStatus.HostUnavailable, result.Status);
        Assert.Null(result.Context);
    }

    [Fact]
    public async Task ResponseBodyIsCoveredByTheRedemptionDeadline()
    {
        using var factory = new CaptureClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new SlowBodyContent()
        });
        var result = await new ToolAuthenticationClient<FrameworkToolAuthenticationContext>(
            factory, Options with { TimeoutSeconds = 1 }).AuthenticateAsync(Request());
        Assert.Equal(ToolAuthenticationStatus.HostUnavailable, result.Status);
        Assert.Null(result.Context);
    }

    [Fact]
    public void OfficialRegistrationDisablesRedirectsCookiesAndRejectsUntrustedConfiguration()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddToolsembleAuthenticationClient<FrameworkToolAuthenticationContext>(Options);
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IHttpMessageHandlerFactory>();
        var handler = factory.CreateHandler(ToolAuthenticationClient<FrameworkToolAuthenticationContext>.HttpClientName);
        while (handler is DelegatingHandler delegating) handler = delegating.InnerHandler!;
        var primary = Assert.IsType<HttpClientHandler>(handler);
        Assert.False(primary.AllowAutoRedirect);
        Assert.False(primary.UseCookies);
        Assert.Throws<ArgumentException>(() => new ServiceCollection()
            .AddToolsembleAuthenticationClient<FrameworkToolAuthenticationContext>(
                Options with { HostOrigin = new Uri("http://tool-host/private") }));
        Assert.Throws<ArgumentException>(() => new ServiceCollection()
            .AddToolsembleAuthenticationClient<FrameworkToolAuthenticationContext>(
                Options with { RegistrationKey = "rules/other" }));
    }

    private static HttpRequest Request()
    {
        var request = new DefaultHttpContext().Request;
        request.Headers[Headers.AuthenticationTicket] = "test-ticket";
        request.Headers[Headers.AuthenticationIntrospectionPath] = "/tool-host/rules/api/introspect";
        return request;
    }

    private static HttpResponseMessage Response(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public sealed class ExtendedContext : FrameworkToolAuthenticationContext
    {
        public string? DomainGrant { get; init; }
    }

    private sealed class UnboundedLengthContent(string body) : HttpContent
    {
        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(Encoding.UTF8.GetBytes(body)).AsTask();
    }

    private sealed class SlowBodyContent : HttpContent
    {
        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new InvalidOperationException("The asynchronous serialization should receive the deadline.");

        protected override Task SerializeToStreamAsync(
            Stream stream, TransportContext? context, CancellationToken cancellationToken) =>
            Task.Delay(Timeout.Infinite, cancellationToken);
    }

    private sealed record CapturedRequest(string Method, string Uri, string? Authorization, bool HasCookie);

    private sealed class CaptureClientFactory : IHttpClientFactory, IDisposable
    {
        private readonly CaptureHandler _handler;
        public List<CapturedRequest> Requests { get; } = [];

        public CaptureClientFactory(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
            _handler = new CaptureHandler(Requests, respond);

        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
        public void Dispose() => _handler.Dispose();
    }

    private sealed class CaptureHandler(
        List<CapturedRequest> requests,
        Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Add(new(request.Method.Method, request.RequestUri!.AbsoluteUri,
                request.Headers.Authorization?.ToString(), request.Headers.Contains("Cookie")));
            return Task.FromResult(respond(request));
        }
    }
}
