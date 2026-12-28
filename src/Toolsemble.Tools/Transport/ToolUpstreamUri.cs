using Microsoft.AspNetCore.Http;

namespace Toolsemble.Tools;

/// <summary>Constructs upstream request URIs without permitting path traversal.</summary>
public static class ToolUpstreamUri
{
    public static bool TryBuild(
        ToolRegistration tool,
        string path,
        QueryString queryString,
        out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(tool.UpstreamBaseUrl)
            || !Uri.TryCreate(tool.UpstreamBaseUrl, UriKind.Absolute, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        var normalizedPath = path.StartsWith("/", StringComparison.Ordinal) ? path : $"/{path}";
        if (ContainsTraversal(normalizedPath))
        {
            return false;
        }

        var target = $"{baseUri.GetLeftPart(UriPartial.Path).TrimEnd('/')}{normalizedPath}";
        if (!Uri.TryCreate(target, UriKind.Absolute, out var targetUri))
        {
            return false;
        }

        if (queryString.HasValue)
        {
            var builder = new UriBuilder(targetUri)
            {
                Query = queryString.Value![1..]
            };
            targetUri = builder.Uri;
        }

        uri = targetUri;
        return true;
    }

    private static bool ContainsTraversal(string path)
    {
        // Validate each decoding layer: upstream servers differ in when they decode
        // path escapes and whether backslashes are treated as separators.
        for (var depth = 0; depth < 8; depth++)
        {
            if (path.Contains('\\')
                || path.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(segment => segment is "." or ".."))
            {
                return true;
            }

            string decoded;
            try
            {
                decoded = Uri.UnescapeDataString(path);
            }
            catch (UriFormatException)
            {
                return true;
            }
            if (decoded == path)
            {
                return false;
            }
            path = decoded;
        }

        return true;
    }
}

