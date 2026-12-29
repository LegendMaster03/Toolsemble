using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Toolsemble.Core.Hosting;

/// <summary>
/// Evaluates access to the development control-plane surface. This does not
/// select a normal site mode or grant editor/application roles by itself.
/// </summary>
public sealed class TrustedPreviewAccessPolicy
{
    private static readonly object OriginalConnectionItemKey = new();

    public const string AppCapabilitiesHeader = "Tailscale-App-Capabilities";
    private readonly string? _capabilityName;
    private readonly int? _trustedIngressPort;

    /// <summary>Header trust is disabled unless the deployment explicitly supplies both values.</summary>
    public TrustedPreviewAccessPolicy(string? capabilityName = null, int? trustedIngressPort = null)
    {
        if (string.IsNullOrWhiteSpace(capabilityName) != !trustedIngressPort.HasValue)
            throw new ArgumentException("A trusted capability and ingress port must be configured together.");
        if (trustedIngressPort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(trustedIngressPort));
        _capabilityName = capabilityName;
        _trustedIngressPort = trustedIngressPort;
    }

    public static void CaptureOriginalConnection(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Items[OriginalConnectionItemKey] = new OriginalConnection(context.Connection.RemoteIpAddress);
    }

    public bool IsAuthorized(HttpContext context, ModeHostingOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);

        var host = NormalizeHost(context.Request.Host.Host);
        if (options.DevelopmentHosts.Contains(host) && IsTrustedLocalRequest(context))
        {
            return true;
        }

        if (_trustedIngressPort is null || context.Connection.LocalPort != _trustedIngressPort)
        {
            return false;
        }

        if (!context.Request.Headers.TryGetValue(AppCapabilitiesHeader, out var headerValues))
        {
            return false;
        }

        foreach (var headerValue in headerValues)
        {
            if (ContainsDevelopmentCapability(headerValue))
            {
                return true;
            }
        }

        return false;
    }

    private bool ContainsDevelopmentCapability(string? serializedCapabilities)
    {
        if (string.IsNullOrWhiteSpace(serializedCapabilities) || serializedCapabilities.Length > 16_384)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(serializedCapabilities, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 16
            });

            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(_capabilityName!, out var capabilityValues)
                || capabilityValues.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            return capabilityValues.GetArrayLength() > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsTrustedLocalRequest(HttpContext context)
    {
        var remoteAddress = context.Items.TryGetValue(OriginalConnectionItemKey, out var value)
            && value is OriginalConnection originalConnection
                ? originalConnection.RemoteIpAddress
                : context.Connection.RemoteIpAddress;

        if (remoteAddress is not null)
        {
            return IPAddress.IsLoopback(remoteAddress);
        }

        // ASP.NET's in-memory TestServer does not create a TCP connection. Its synthetic
        // requests therefore have no peer address and zero local/remote ports. An actual
        // established network request can not match this shape.
        return context.Connection.LocalPort == 0 && context.Connection.RemotePort == 0;
    }

    private sealed record OriginalConnection(IPAddress? RemoteIpAddress);

    private static string NormalizeHost(string host)
    {
        var normalizedHost = host.ToLowerInvariant();
        return normalizedHost.StartsWith("www.", StringComparison.Ordinal)
            ? normalizedHost[4..]
            : normalizedHost;
    }
}
