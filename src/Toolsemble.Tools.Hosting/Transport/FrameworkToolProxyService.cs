
namespace Toolsemble.Tools.Hosting;

public interface IToolProxyService
{
    Task ProxyAsync(
        HttpContext context,
        ToolRegistration tool,
        string path,
        CancellationToken cancellationToken = default);

    Task ProxyAuthenticatedAsync(
        HttpContext context,
        ToolRegistration tool,
        string path,
        string authenticationTicket,
        string introspectionPath,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Forwards Tool HTTP traffic to allowed upstreams while removing hop-by-hop,
/// browser credential, and untrusted forwarding headers. Authenticated proxy
/// requests carry a server-issued Tool ticket, not the browser's cookie.
/// </summary>
public class FrameworkToolProxyService : IToolProxyService
{
    private static readonly HashSet<string> HopByHopHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection",
        "Keep-Alive",
        "Proxy-Authenticate",
        "Proxy-Authorization",
        "TE",
        "Trailer",
        "Transfer-Encoding",
        "Upgrade"
    };

    private static readonly HashSet<string> BlockedRequestHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization",
        "Cookie",
        "Host",
        "X-Forwarded-Host",
        "X-Forwarded-Proto",
        "X-Forwarded-Prefix"
    };

    private static readonly HashSet<string> BlockedResponseHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Set-Cookie"
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IToolUpstreamPolicy _upstreamPolicy;
    private readonly ToolWireHeaders _wireHeaders;

    public FrameworkToolProxyService(
        IHttpClientFactory httpClientFactory,
        IToolUpstreamPolicy upstreamPolicy,
        ToolWireHeaders? wireHeaders = null)
    {
        _httpClientFactory = httpClientFactory;
        _upstreamPolicy = upstreamPolicy;
        _wireHeaders = wireHeaders ?? new ToolWireHeaders();
    }

    public Task ProxyAsync(
        HttpContext context,
        ToolRegistration tool,
        string path,
        CancellationToken cancellationToken = default) =>
        ProxyCoreAsync(context, tool, path, trustedRequestHeaders: null, cancellationToken);

    /// <summary>Proxies with only a trusted host-issued ticket; never forwards browser credentials.</summary>
    public Task ProxyAuthenticatedAsync(
        HttpContext context,
        ToolRegistration tool,
        string path,
        string authenticationTicket,
        string introspectionPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authenticationTicket);
        ArgumentException.ThrowIfNullOrWhiteSpace(introspectionPath);

        IReadOnlyDictionary<string, string> trustedHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [_wireHeaders.AuthenticationTicket] = authenticationTicket,
            [_wireHeaders.AuthenticationIntrospectionPath] = introspectionPath
        };

        return ProxyCoreAsync(context, tool, path, trustedHeaders, cancellationToken);
    }

    private async Task ProxyCoreAsync(
        HttpContext context,
        ToolRegistration tool,
        string path,
        IReadOnlyDictionary<string, string>? trustedRequestHeaders,
        CancellationToken cancellationToken)
    {
        if (!_upstreamPolicy.TryBuild(tool, path, context.Request.QueryString, out var upstreamUri, out _)
            || upstreamUri is null)
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            return;
        }

        try
        {
            using var upstreamRequest = new HttpRequestMessage(new HttpMethod(context.Request.Method), upstreamUri);
            if (HasRequestBody(context.Request))
            {
                upstreamRequest.Content = new StreamContent(context.Request.Body);
            }

            CopyRequestHeaders(context, upstreamRequest, tool);
            if (trustedRequestHeaders is not null)
            {
                foreach (var header in trustedRequestHeaders)
                {
                    upstreamRequest.Headers.Remove(header.Key);
                    upstreamRequest.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            using var upstreamResponse = await SendUpstreamAsync(
                context,
                tool,
                upstreamRequest,
                cancellationToken);

            if ((int)upstreamResponse.StatusCode is >= 300 and < 400
                && upstreamResponse.StatusCode != System.Net.HttpStatusCode.NotModified)
            {
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
                return;
            }

            context.Response.StatusCode = (int)upstreamResponse.StatusCode;
            CopyResponseHeaders(context.Response, upstreamResponse);
            if (trustedRequestHeaders is not null)
            {
                context.Response.Headers.CacheControl = "no-store";
            }

            if (!HttpMethods.IsHead(context.Request.Method)
                && upstreamResponse.StatusCode != System.Net.HttpStatusCode.NotModified)
            {
                await upstreamResponse.Content.CopyToAsync(context.Response.Body, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            context.Response.StatusCode = StatusCodes.Status504GatewayTimeout;
        }
        catch (HttpRequestException exception) when (IsRequestBodyTooLarge(exception))
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        }
        catch (BadHttpRequestException exception)
            when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        }
        catch (HttpRequestException)
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
    }

    private async Task<HttpResponseMessage> SendUpstreamAsync(
        HttpContext context,
        ToolRegistration tool,
        HttpRequestMessage upstreamRequest,
        CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(ToolHttpClientNames.Proxy);
        using var timing = ServerTimingMiddleware.BeginToolTiming(context, tool.Key);
        return await client.SendAsync(
            upstreamRequest,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
    }

    private static bool HasRequestBody(HttpRequest request) =>
        request.ContentLength > 0
        || request.Headers.ContainsKey("Transfer-Encoding")
        || HttpMethods.IsPost(request.Method)
        || HttpMethods.IsPut(request.Method)
        || HttpMethods.IsPatch(request.Method);

    private void CopyRequestHeaders(
        HttpContext context,
        HttpRequestMessage upstreamRequest,
        ToolRegistration tool)
    {
        var connectionHeaders = ConnectionHeaderNames(context.Request.Headers.Connection.Select(value => value ?? string.Empty));
        foreach (var header in context.Request.Headers)
        {
            if (HopByHopHeaders.Contains(header.Key)
                || IsBlockedRequestHeader(header.Key)
                || connectionHeaders.Contains(header.Key))
            {
                continue;
            }

            if (!upstreamRequest.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray()))
            {
                upstreamRequest.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
            }
        }

        upstreamRequest.Headers.TryAddWithoutValidation("X-Forwarded-Host", context.Request.Host.Value);
        upstreamRequest.Headers.TryAddWithoutValidation("X-Forwarded-Proto", context.Request.Scheme);
        if (tool.Kind == ToolKind.Application && !string.IsNullOrWhiteSpace(tool.Slug))
        {
            upstreamRequest.Headers.TryAddWithoutValidation("X-Forwarded-Prefix", $"/tools/{tool.Slug}");
            upstreamRequest.Headers.TryAddWithoutValidation(_wireHeaders.ContextUrl, $"/tool-host/{tool.Slug}/context");
        }
    }

    private bool IsBlockedRequestHeader(string headerName) =>
        BlockedRequestHeaders.Contains(headerName)
        || headerName.Equals(_wireHeaders.ContextUrl, StringComparison.OrdinalIgnoreCase)
        || _wireHeaders.IsReservedCapabilityHeader(headerName);

    private bool IsBlockedResponseHeader(string headerName) =>
        BlockedResponseHeaders.Contains(headerName)
        || _wireHeaders.IsReservedCapabilityHeader(headerName);

    private void CopyResponseHeaders(HttpResponse response, HttpResponseMessage upstreamResponse)
    {
        var connectionHeaders = ConnectionHeaderNames(upstreamResponse.Headers.Connection);
        foreach (var header in upstreamResponse.Headers)
        {
            if (HopByHopHeaders.Contains(header.Key) || IsBlockedResponseHeader(header.Key)
                || connectionHeaders.Contains(header.Key))
            {
                continue;
            }

            SetOrAppendResponseHeader(response, header.Key, header.Value.ToArray());
        }

        foreach (var header in upstreamResponse.Content.Headers)
        {
            if (HopByHopHeaders.Contains(header.Key) || IsBlockedResponseHeader(header.Key)
                || connectionHeaders.Contains(header.Key))
            {
                continue;
            }

            SetOrAppendResponseHeader(response, header.Key, header.Value.ToArray());
        }

        response.Headers.Remove("transfer-encoding");
    }

    private static void SetOrAppendResponseHeader(
        HttpResponse response,
        string headerName,
        string[] values)
    {
        if (headerName.Equals(ServerTimingMiddleware.HeaderName, StringComparison.OrdinalIgnoreCase))
        {
            response.Headers.Append(headerName, values);
            return;
        }

        response.Headers[headerName] = values;
    }

    private static bool IsRequestBodyTooLarge(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is BadHttpRequestException badRequest
                && badRequest.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                return true;
            }
        }

        return false;
    }

    private static HashSet<string> ConnectionHeaderNames(IEnumerable<string> values) =>
        values.SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
}
