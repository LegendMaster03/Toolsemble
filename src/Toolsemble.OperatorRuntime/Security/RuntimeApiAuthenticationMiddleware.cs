using System.Security.Cryptography;
using System.Text;
using Toolsemble.OperatorRuntime.Configuration;

namespace Toolsemble.OperatorRuntime.Security;

public sealed class RuntimeApiAuthenticationMiddleware(
    RequestDelegate next,
    OperatorRuntimeOptions options)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!RequiresRuntimeAuthentication(context.Request.Path))
        {
            await next(context);
            return;
        }

        var authorization = context.Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        if (!authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !FixedTimeEquals(authorization[prefix.Length..], options.RuntimeApiToken))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "Unauthorized runtime client." });
            return;
        }

        await next(context);
    }

    private static bool RequiresRuntimeAuthentication(PathString path) =>
        // ASP.NET route matching is case-insensitive; enforce the same boundary here.
        path.StartsWithSegments("/api/v1", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase);

    private static bool FixedTimeEquals(string supplied, string? expected)
    {
        if (string.IsNullOrEmpty(expected))
        {
            return false;
        }

        var suppliedBytes = Encoding.UTF8.GetBytes(supplied);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        return suppliedBytes.Length == expectedBytes.Length
            && CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes);
    }
}
