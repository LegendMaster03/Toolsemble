using Microsoft.AspNetCore.Authorization;
using Toolsemble.Content;
using Toolsemble.Identity;

namespace Toolsemble.Web.Hosting;

internal sealed class ModeEditorRequirement : IAuthorizationRequirement { }

/// <summary>Fail-closed normal-mode editor policy using only the authenticated identity and configured host.</summary>
internal sealed class ModeEditorAuthorizationHandler(IHttpContextAccessor accessor,
    Toolsemble.Tools.Hosting.IToolRequestModeResolver modes, FrameworkRoleHierarchy roles)
    : AuthorizationHandler<ModeEditorRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context,
        ModeEditorRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated == true
            && accessor.HttpContext is { } request
            && modes.ResolveMode(request) is { } mode
            && roles.PrincipalHasScopedRole(context.User, mode, FrameworkAccountRoles.Editor))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}
