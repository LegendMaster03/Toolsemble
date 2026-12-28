using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Toolsemble.Identity;

/// <summary>
/// Opt-in extension of the ordinary account endpoints with a password-confirmed
/// deletion route. Hosts supply presentation views and transactional cleanup.
/// </summary>
public abstract class FrameworkAccountDeletionControllerBase<TUser, TContext>(
    UserManager<TUser> users,
    SignInManager<TUser> signIn,
    FrameworkAccountDeletionService<TUser, TContext> deletion,
    ILogger logger) : FrameworkAccountControllerBase<TUser>(users, signIn, logger)
    where TUser : IdentityUser<Guid>, IFrameworkManagedAccount, new()
    where TContext : IdentityDbContext<TUser, IdentityRole<Guid>, Guid>
{
    [Authorize]
    [HttpGet("delete")]
    public IActionResult Delete() => View(new DeleteAccountViewModel());

    [Authorize]
    [HttpPost("delete")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("authentication")]
    public async Task<IActionResult> Delete(DeleteAccountViewModel model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await AccountUsers.GetUserAsync(User);
        var result = await deletion.DeleteAsync(user, model.Password);
        switch (result.Kind)
        {
            case AccountDeletionOutcomeKind.InvalidAccount:
                await AccountSignIn.SignOutAsync();
                return RedirectToAction(nameof(Login));
            case AccountDeletionOutcomeKind.Forbidden:
                return Forbid();
            case AccountDeletionOutcomeKind.InvalidPassword:
                ModelState.AddModelError(nameof(model.Password), result.Message!);
                return View(model);
            case AccountDeletionOutcomeKind.Rejected:
                ModelState.AddModelError(string.Empty, result.Message!);
                return View(model);
            case AccountDeletionOutcomeKind.Completed:
                await AccountSignIn.SignOutAsync();
                return RedirectToAction(nameof(Deleted));
            default:
                throw new InvalidOperationException("Unknown account deletion outcome.");
        }
    }

    [AllowAnonymous]
    [HttpGet("deleted")]
    public IActionResult Deleted() => View();
}
