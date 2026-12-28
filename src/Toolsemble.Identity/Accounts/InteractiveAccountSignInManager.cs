using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Toolsemble.Identity;

/// <summary>
/// Restricts ordinary interactive Identity sign-in to human accounts.
/// Operator service principals instead authenticate through their dedicated
/// credential and browser-bootstrap paths.
/// </summary>
public class InteractiveAccountSignInManager<TUser> : SignInManager<TUser> where TUser : class, IFrameworkAccount
{
    public InteractiveAccountSignInManager(
        UserManager<TUser> userManager,
        IHttpContextAccessor contextAccessor,
        IUserClaimsPrincipalFactory<TUser> claimsFactory,
        IOptions<IdentityOptions> optionsAccessor,
        ILogger<SignInManager<TUser>> logger,
        IAuthenticationSchemeProvider schemes,
        IUserConfirmation<TUser> confirmation)
        : base(
            userManager,
            contextAccessor,
            claimsFactory,
            optionsAccessor,
            logger,
            schemes,
            confirmation)
    {
    }

    public override Task<bool> CanSignInAsync(TUser user) =>
        user.IsInteractiveAccount
            ? base.CanSignInAsync(user)
            : Task.FromResult(false);
}
