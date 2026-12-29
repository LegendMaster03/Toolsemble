using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Toolsemble.Tools;

public interface IToolAuthenticationClient<TContext> where TContext : FrameworkToolAuthenticationContext
{
    /// <summary>
    /// Redeems the host-issued ticket once for this incoming HTTP request.
    /// The Tool remains responsible for authorizing the returned context.
    /// </summary>
    Task<ToolAuthenticationResult<TContext>> AuthenticateAsync(
        HttpRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Server-side ticket redemption. Register through AddToolsembleAuthenticationClient
/// to use the restricted, cookie-free and redirect-free HTTP transport.
/// </summary>
public sealed class ToolAuthenticationClient<TContext> : IToolAuthenticationClient<TContext>
    where TContext : FrameworkToolAuthenticationContext
{
    public const string HttpClientName = "Toolsemble.ToolAuthentication";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IHttpClientFactory _clients;
    private readonly ToolAuthenticationClientOptions _options;
    private readonly ToolWireHeaders _headers;

    // Scoped service plus request-scoped task coalescing: a ticket is one-use even
    // when several authorization checks inspect the same request concurrently.
    private readonly object _requestCacheKey = new();

    public ToolAuthenticationClient(IHttpClientFactory clients, ToolAuthenticationClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _clients = clients;
        _options = options;
        _headers = new ToolWireHeaders(options.HeaderPrefix);
    }

    public Task<ToolAuthenticationResult<TContext>> AuthenticateAsync(
        HttpRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var items = request.HttpContext.Items;
        Task<ToolAuthenticationResult<TContext>> redemption;
        lock (items)
        {
            if (items.TryGetValue(_requestCacheKey, out var cached))
                redemption = (Task<ToolAuthenticationResult<TContext>>)cached!;
            else
            {
                redemption = RedeemAsync(request.Headers, request.HttpContext.RequestAborted);
                items[_requestCacheKey] = redemption;
            }
        }

        // Cancel an individual waiter without reissuing a one-use capability.
        return cancellationToken.CanBeCanceled ? redemption.WaitAsync(cancellationToken) : redemption;
    }

    private async Task<ToolAuthenticationResult<TContext>> RedeemAsync(
        IHeaderDictionary headers, CancellationToken requestAborted)
    {
        var hasTicket = headers.TryGetValue(_headers.AuthenticationTicket, out var ticketValues);
        var hasPath = headers.TryGetValue(_headers.AuthenticationIntrospectionPath, out var pathValues);
        if (!hasTicket && !hasPath)
            return Result(ToolAuthenticationStatus.NoTicket);

        // Neither header is proof of identity. Reject ambiguous or mismatched
        // headers before making a network call; never follow a supplied URL.
        if (!hasTicket || !hasPath
            || !TrySingleToken(ticketValues, out var ticket)
            || pathValues.Count != 1 || pathValues[0] is not { } path
            || !_options.MatchesIntrospectionPath(path))
            return Result(ToolAuthenticationStatus.Rejected);

        // HttpClient's ResponseHeadersRead timeout covers only headers. Keep
        // the same deadline active while the bounded JSON body is consumed.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        deadline.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        var operationToken = deadline.Token;
        using var client = _clients.CreateClient(HttpClientName);
        using var outbound = new HttpRequestMessage(HttpMethod.Post, new Uri(_options.HostOrigin, path));
        outbound.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ticket);
        outbound.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        try
        {
            using var response = await client.SendAsync(outbound, HttpCompletionOption.ResponseHeadersRead, operationToken);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                return Result(ToolAuthenticationStatus.Rejected);

            if (!response.IsSuccessStatusCode
                || response.Content.Headers.ContentLength > _options.MaximumResponseBytes)
                return Result(ToolAuthenticationStatus.HostUnavailable);

            // Bound the decoded context body as well as its advertised length.
            await response.Content.LoadIntoBufferAsync(_options.MaximumResponseBytes, operationToken);
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(operationToken));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("contractVersion", out var version)
                || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var contractVersion) || contractVersion != 1)
                return Result(ToolAuthenticationStatus.Rejected);

            var context = root.Deserialize<TContext>(JsonOptions);
            if (context is null || context.ContractVersion != 1
                || !string.Equals(context.RegistrationKey, _options.RegistrationKey, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(context.SiteMode)
                || context.User is null || string.IsNullOrWhiteSpace(context.User.Id)
                || context.GlobalRoles is null || context.ScopedRoles is null)
                return Result(ToolAuthenticationStatus.Rejected);

            return new(ToolAuthenticationStatus.Authenticated, context);
        }
        catch (JsonException)
        {
            return Result(ToolAuthenticationStatus.Rejected);
        }
        catch (HttpRequestException)
        {
            return Result(ToolAuthenticationStatus.HostUnavailable);
        }
        catch (IOException)
        {
            return Result(ToolAuthenticationStatus.HostUnavailable);
        }
        catch (OperationCanceledException) when (!requestAborted.IsCancellationRequested)
        {
            return Result(ToolAuthenticationStatus.HostUnavailable);
        }
    }

    private static bool TrySingleToken(StringValues values, out string token)
    {
        token = values.Count == 1 ? values[0] ?? string.Empty : string.Empty;
        return token.Length is > 0 and <= 4096
            && token.All(character => char.IsAsciiLetterOrDigit(character)
                || character is '-' or '.' or '_' or '~' or '+' or '/' or '=');
    }

    private static ToolAuthenticationResult<TContext> Result(ToolAuthenticationStatus status) => new(status);
}
