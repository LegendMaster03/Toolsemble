using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Toolsemble.Tools.Hosting;

/// <summary>
/// Implements the shared Tool Host session, introspection, delegation and upstream endpoints.
/// </summary>
[Authorize]
[Route("tool-host/{slug}/api")]
public sealed class ToolHostApiController : ToolHostRequestControllerBase
{
    private readonly IFrameworkToolAuthenticationContextProvider _authenticationContextFactory;
    private readonly IToolProxyService _toolProxyService;
    private readonly IToolDelegationCapabilities<FrameworkToolAuthenticationContext> _delegationCapabilities;
    private readonly IToolUpstreamPolicy _upstreamPolicy;
    private readonly IConfiguration _configuration;
    private readonly IToolTicketService<FrameworkToolAuthenticationContext> _tickets;
    private readonly FrameworkRoleHierarchy _roles;
    private readonly ToolWireHeaders _headers;

    public ToolHostApiController(
        IToolRegistry toolRegistry,
        IToolRequestModeResolver modeResolver,
        FrameworkToolAccessPolicy accessPolicy,
        FrameworkRoleHierarchy roles,
        IToolTicketService<FrameworkToolAuthenticationContext> tickets,
        ToolWireHeaders headers,
        IFrameworkToolAuthenticationContextProvider authenticationContextFactory,
        IToolProxyService toolProxyService,
        IToolDelegationCapabilities<FrameworkToolAuthenticationContext> delegationCapabilities,
        IToolUpstreamPolicy upstreamPolicy,
        IConfiguration configuration)
        : base(toolRegistry, modeResolver, accessPolicy)
    {
        _roles = roles;
        _tickets = tickets;
        _headers = headers;
        _authenticationContextFactory = authenticationContextFactory;
        _toolProxyService = toolProxyService;
        _delegationCapabilities = delegationCapabilities;
        _upstreamPolicy = upstreamPolicy;
        _configuration = configuration;
    }

    [HttpGet("session")]
    public async Task<IActionResult> Session(string slug, CancellationToken cancellationToken)
    {
        var access = await ResolveToolAndUserAsync(slug, cancellationToken);
        if (access.Result is not null)
        {
            return access.Result;
        }

        Response.Headers.CacheControl = "no-store";

        return Ok(new ToolHostApiSession
        {
            ToolKey = access.Tool!.Key,
            ToolSlug = access.Tool.Slug!,
            SiteMode = ModeResolver.ResolveMode(HttpContext)!,
            User = BuildUserContext(access.UserId!),
            GlobalRoles = BuildEffectiveGlobalRoles()
        });
    }

    /// <summary>
    /// Gateway for an Embedded Module to call its Tool backend. Anonymous requests are proxied only
    /// when the Tool is explicitly registered with AllowAnonymous=true, and receive no trusted
    /// identity headers. Authenticated requests retain the ticket/introspection contract.
    /// </summary>
    [AllowAnonymous]
    [DisableFormValueModelBinding]
    [AcceptVerbs("GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")]
    [Route("upstream")]
    [Route("upstream/{**proxyPath}")]
    public async Task<IActionResult> Upstream(
        [FromRoute] string slug,
        [FromRoute] string? proxyPath,
        CancellationToken cancellationToken)
    {
        var tool = await ResolveAvailableToolAsync(slug, cancellationToken);
        if (tool is null || tool.IntegrationType != ToolIntegrationType.EmbeddedModule)
        {
            return NotFound();
        }

        if (ToolIntegrationContractPolicy.GetUnsupportedReason(tool) is { } contractError)
        {
            return Problem(
                title: "Unsupported tool integration contract",
                detail: contractError,
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (string.IsNullOrWhiteSpace(tool.UpstreamBaseUrl))
        {
            return NotFound();
        }

        var upstreamPath = string.IsNullOrWhiteSpace(proxyPath) ? "/" : $"/{proxyPath}";
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userId))
        {
            if (User.Identity?.IsAuthenticated == true || !tool.AllowAnonymous)
            {
                return Challenge();
            }

            await _toolProxyService.ProxyAsync(
                HttpContext,
                tool,
                upstreamPath,
                cancellationToken);
            return new EmptyResult();
        }

        var authenticationContext = await _authenticationContextFactory.CreateAsync(
            tool,
            User,
            ModeResolver.ResolveMode(HttpContext)!,
            cancellationToken);
        if (authenticationContext is null)
        {
            return Forbid();
        }

        var ticket = _tickets.Issue(authenticationContext);
        var introspectionPath = AuthenticationIntrospectionPath(tool);

        await _toolProxyService.ProxyAuthenticatedAsync(
            HttpContext,
            tool,
            upstreamPath,
            ticket,
            introspectionPath,
            cancellationToken);
        return new EmptyResult();
    }

    /// <summary>
    /// Redeems a one-time authentication ticket presented by an application backend. This legacy
    /// slug route is retained for existing application integrations. Tickets issued before stable
    /// registration keys were added remain redeemable because their authoritative scope was the
    /// application slug.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("introspect")]
    public async Task<IActionResult> Introspect(
        string slug,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var registration = await ToolRegistry.GetBySlugAsync(slug, cancellationToken);
        return IntrospectRegistration(registration?.Key ?? slug, registration);
    }

    /// <summary>
    /// Stable-key introspection endpoint used by headless services. It deliberately has no public
    /// /tools route counterpart.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("~/tool-host/registrations/{registrationKey}/api/introspect")]
    public async Task<IActionResult> IntrospectRegistrationByKey(
        string registrationKey,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var registration = await ToolRegistry.GetByKeyAsync(registrationKey, cancellationToken);
        return registration is null
            ? Unauthorized()
            : IntrospectRegistration(registration.Key, registration);
    }

    [AllowAnonymous]
    [DisableFormValueModelBinding]
    [AcceptVerbs("GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")]
    [Route("delegate/{targetKey}/upstream")]
    [Route("delegate/{targetKey}/upstream/{**proxyPath}")]
    public async Task<IActionResult> DelegatedUpstream(
        [FromRoute] string slug,
        [FromRoute] string targetKey,
        [FromRoute] string? proxyPath,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var sourceTool = await ToolRegistry.GetBySlugAsync(slug, cancellationToken);
        if (sourceTool is null || sourceTool.Kind != ToolKind.Application)
        {
            return Unauthorized();
        }

        return await DelegatedUpstreamCoreAsync(
            sourceTool,
            targetKey,
            proxyPath,
            cancellationToken);
    }

    [AllowAnonymous]
    [DisableFormValueModelBinding]
    [AcceptVerbs("GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")]
    [Route("~/tool-host/registrations/{sourceKey}/api/delegate/{targetKey}/upstream")]
    [Route("~/tool-host/registrations/{sourceKey}/api/delegate/{targetKey}/upstream/{**proxyPath}")]
    public async Task<IActionResult> DelegatedUpstreamByKey(
        [FromRoute] string sourceKey,
        [FromRoute] string targetKey,
        [FromRoute] string? proxyPath,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var sourceTool = await ToolRegistry.GetByKeyAsync(sourceKey, cancellationToken);
        if (sourceTool is null)
        {
            return Unauthorized();
        }

        return await DelegatedUpstreamCoreAsync(
            sourceTool,
            targetKey,
            proxyPath,
            cancellationToken);
    }

    private IActionResult IntrospectRegistration(
        string registrationKey,
        ToolRegistration? registration)
    {
        Response.Headers.CacheControl = "no-store";

        if (!TryReadBearerToken(out var ticket)
            || !_tickets.TryRedeem(
                registrationKey,
                ticket,
                out var context)
            || context is null)
        {
            return Unauthorized();
        }

        string? sourceCapability = null;
        if (registration is not null && CanIssueDelegationCapability(registration, context))
        {
            sourceCapability = _delegationCapabilities.Issue(registration.Key, context);
            Response.Headers[_headers.DelegationCapability] = sourceCapability;
            Response.Headers[_headers.DelegationPath] = DelegationPathTemplate(registration);
        }

        if (registration is not null && CanIssuePrivateTunnelCapability(registration, context))
        {
            sourceCapability ??= _delegationCapabilities.Issue(registration.Key, context);
            Response.Headers[_headers.PrivateTunnelCapability] = sourceCapability;
        }

        return Ok(context);
    }

    private async Task<IActionResult> DelegatedUpstreamCoreAsync(
        ToolRegistration sourceTool,
        string targetKey,
        string? proxyPath,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";

        if (!TryReadBearerToken(out var capability)
            || !_delegationCapabilities.TryUse(
                sourceTool.Key,
                capability,
                out var sourceContext)
            || sourceContext is null)
        {
            return Unauthorized();
        }

        if (!IsDelegationSourceAvailable(sourceTool, sourceContext.SiteMode))
        {
            return Unauthorized();
        }

        if (!sourceTool.DelegationTargets.Contains(
                targetKey,
                StringComparer.OrdinalIgnoreCase))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var targetTool = await ToolRegistry.GetByKeyAsync(targetKey, cancellationToken);
        if (targetTool is null
            || !targetTool.Enabled
            || !AccessPolicy.IsVisibleInMode(targetTool, sourceContext.SiteMode))
        {
            return NotFound();
        }

        if (!IsDelegationTargetSupported(targetTool, out var contractError))
        {
            return Problem(
                title: "Unsupported tool integration contract",
                detail: contractError,
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var upstreamPath = string.IsNullOrWhiteSpace(proxyPath) ? "/" : $"/{proxyPath}";
        if (!_upstreamPolicy.TryBuild(
                targetTool,
                upstreamPath,
                Request.QueryString,
                out _,
                out _))
        {
            return StatusCode(StatusCodes.Status502BadGateway);
        }

        var targetContext = await _authenticationContextFactory.CreateDelegatedAsync(
            targetTool,
            sourceContext,
            cancellationToken);
        if (targetContext is null)
        {
            return Unauthorized();
        }

        var targetTicket = _tickets.Issue(targetContext);
        var introspectionPath = AuthenticationIntrospectionPath(targetTool);

        await _toolProxyService.ProxyAuthenticatedAsync(
            HttpContext,
            targetTool,
            upstreamPath,
            targetTicket,
            introspectionPath,
            cancellationToken);
        return new EmptyResult();
    }

    private bool CanIssueDelegationCapability(
        ToolRegistration sourceTool,
        FrameworkToolAuthenticationContext context) =>
        sourceTool.Enabled
        && sourceTool.DelegationTargets.Count > 0
        && AccessPolicy.IsVisibleInMode(sourceTool, context.SiteMode)
        && IsDelegationSourceSupported(sourceTool);

    private bool CanIssuePrivateTunnelCapability(
        ToolRegistration sourceTool,
        FrameworkToolAuthenticationContext context) =>
        sourceTool.Enabled
        && ToolPrivateTunnelPolicy.HasTargets(_configuration, sourceTool.Key)
        && AccessPolicy.IsVisibleInMode(sourceTool, context.SiteMode)
        && ToolPrivateTunnelPolicy.IsSupportedSource(sourceTool);

    private bool IsDelegationSourceAvailable(ToolRegistration sourceTool, string siteMode) =>
        sourceTool.Enabled
        && AccessPolicy.IsVisibleInMode(sourceTool, siteMode)
        && IsDelegationSourceSupported(sourceTool);

    private static bool IsDelegationSourceSupported(ToolRegistration sourceTool) =>
        sourceTool.Kind == ToolKind.Service
        || (sourceTool.Kind == ToolKind.Application
            && sourceTool.IntegrationType == ToolIntegrationType.EmbeddedModule
            && ToolIntegrationContractPolicy.IsSupported(sourceTool));

    private static bool IsDelegationTargetSupported(
        ToolRegistration targetTool,
        out string? error)
    {
        error = null;
        if (targetTool.Kind == ToolKind.Service)
        {
            return true;
        }

        if (targetTool.Kind != ToolKind.Application
            || targetTool.IntegrationType != ToolIntegrationType.EmbeddedModule)
        {
            error = "Delegated application targets must use the Embedded Module integration contract.";
            return false;
        }

        error = ToolIntegrationContractPolicy.GetUnsupportedReason(targetTool);
        return error is null;
    }

    private static string AuthenticationIntrospectionPath(ToolRegistration tool) =>
        tool.Kind == ToolKind.Application && !string.IsNullOrWhiteSpace(tool.Slug)
            ? $"/tool-host/{tool.Slug}/api/introspect"
            : $"/tool-host/registrations/{tool.Key}/api/introspect";

    private static string DelegationPathTemplate(ToolRegistration sourceTool) =>
        sourceTool.Kind == ToolKind.Application && !string.IsNullOrWhiteSpace(sourceTool.Slug)
            ? $"/tool-host/{sourceTool.Slug}/api/delegate/{{targetSlug}}/upstream"
            : $"/tool-host/registrations/{sourceTool.Key}/api/delegate/{{targetKey}}/upstream";

    private bool TryReadBearerToken(out string token)
    {
        token = string.Empty;
        var authorization = Request.Headers.Authorization.ToString();
        const string bearerPrefix = "Bearer ";
        if (!authorization.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        token = authorization[bearerPrefix.Length..].Trim();
        return !string.IsNullOrWhiteSpace(token);
    }

    private IReadOnlyList<string> BuildEffectiveGlobalRoles() =>
        _roles.GlobalRoleNames
            .Where(role => _roles.PrincipalHasGlobalRole(User, role))
            .OrderBy(role => role, StringComparer.Ordinal)
            .ToArray();

    private ToolHostUserContext BuildUserContext(string userId) => new()
    {
        Id = userId,
        DisplayName = User.FindFirstValue(AccountClaimTypes.DisplayName)
            ?? User.Identity?.Name
            ?? string.Empty
    };
}
