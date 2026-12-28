using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;

namespace Toolsemble.Identity;

/// <summary>
/// Shared human-account endpoints. Concrete installations own database entities,
/// email addressing, profile and account deletion, and explicitly configure Identity
/// authentication, rate limits and routes. No ordinary registration grants roles.
/// </summary>
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public abstract class FrameworkAccountControllerBase<TUser>(
    UserManager<TUser> userManager, SignInManager<TUser> signInManager, ILogger logger) : Controller
    where TUser : IdentityUser<Guid>, IFrameworkManagedAccount, new()
{
    protected UserManager<TUser> AccountUsers { get; } = userManager;
    protected SignInManager<TUser> AccountSignIn { get; } = signInManager;

    protected virtual bool RegistrationEnabled => true;
    protected virtual bool ConfirmationAvailable => true;

    /// <summary>Delivers the confirmation token through the installation's configured sender.</summary>
    protected abstract Task SendConfirmationEmailAsync(TUser user, CancellationToken cancellationToken);

    [AllowAnonymous]
    [HttpGet("login")]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index");
        }

        return View(new LoginViewModel { ReturnUrl = NormalizeReturnUrl(returnUrl) });
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("authentication")]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        model.ReturnUrl = NormalizeReturnUrl(model.ReturnUrl);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var email = model.Email.Trim();
        var user = await AccountUsers.FindByEmailAsync(email);
        if (user is null || user.DeletedAt is not null || !user.IsInteractiveAccount)
        {
            ModelState.AddModelError(string.Empty, "Invalid email or password.");
            return View(model);
        }

        var result = await AccountSignIn.PasswordSignInAsync(
            user,
            model.Password,
            model.RememberMe,
            lockoutOnFailure: true);

        if (result.Succeeded)
        {
            return LocalRedirect(model.ReturnUrl ?? "/");
        }

        if (result.IsLockedOut)
        {
            ModelState.AddModelError(string.Empty, "Too many failed login attempts. Try again later.");
        }
        else if (result.IsNotAllowed)
        {
            ModelState.AddModelError(
                string.Empty,
                "This account is not available for sign-in. If your email has not been confirmed, request a new confirmation email below.");
        }
        else
        {
            ModelState.AddModelError(string.Empty, "Invalid email or password.");
        }

        return View(model);
    }

    [AllowAnonymous]
    [HttpGet("register")]
    public IActionResult Register()
    {
        if (!RegistrationEnabled) return NotFound();
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index");
        }

        return View(new RegisterViewModel());
    }

    [AllowAnonymous]
    [HttpPost("register")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("authentication")]
    public async Task<IActionResult> Register(RegisterViewModel model, CancellationToken cancellationToken)
    {
        if (!RegistrationEnabled) return NotFound();
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var email = model.Email.Trim();
        var displayName = model.DisplayName.Trim();
        if (displayName.Length == 0)
        {
            ModelState.AddModelError(nameof(model.DisplayName), "Display name is required.");
            return View(model);
        }

        var user = new TUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            DisplayName = displayName,
            CreatedAt = DateTimeOffset.UtcNow
        };

        var result = await AccountUsers.CreateAsync(user, model.Password);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }

            return View(model);
        }

        try
        {
            await SendConfirmationEmailAsync(user, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to send initial confirmation email for user {UserId}.", user.Id);
            await AccountUsers.DeleteAsync(user);
            ModelState.AddModelError(
                string.Empty,
                "We could not send the confirmation email. Please try again later.");
            return View(model);
        }

        return RedirectToAction(nameof(RegistrationPending));
    }

    [AllowAnonymous]
    [HttpGet("registration-pending")]
    public IActionResult RegistrationPending() => View();

    [AllowAnonymous]
    [HttpGet("confirm-email")]
    public async Task<IActionResult> ConfirmEmail(Guid userId, string? code)
    {
        if (userId == Guid.Empty || string.IsNullOrWhiteSpace(code))
        {
            ViewData["EmailConfirmationSucceeded"] = false;
            return View();
        }

        var user = await AccountUsers.FindByIdAsync(userId.ToString());
        if (user is null || user.DeletedAt is not null || !user.IsInteractiveAccount)
        {
            ViewData["EmailConfirmationSucceeded"] = false;
            return View();
        }

        string token;
        try
        {
            token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
        }
        catch (FormatException)
        {
            ViewData["EmailConfirmationSucceeded"] = false;
            return View();
        }

        var result = await AccountUsers.ConfirmEmailAsync(user, token);
        ViewData["EmailConfirmationSucceeded"] = result.Succeeded;
        return View();
    }

    [AllowAnonymous]
    [HttpGet("resend-confirmation")]
    public IActionResult ResendConfirmation()
    {
        if (!ConfirmationAvailable) return NotFound();
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index");
        }

        return View(new ResendConfirmationViewModel());
    }

    [AllowAnonymous]
    [HttpPost("resend-confirmation")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("authentication")]
    public async Task<IActionResult> ResendConfirmation(
        ResendConfirmationViewModel model,
        CancellationToken cancellationToken)
    {
        if (!ConfirmationAvailable) return NotFound();
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await AccountUsers.FindByEmailAsync(model.Email.Trim());
        if (user is not null && user.IsInteractiveAccount && user.DeletedAt is null && !await AccountUsers.IsEmailConfirmedAsync(user))
        {
            try
            {
                await SendConfirmationEmailAsync(user, cancellationToken);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Failed to resend confirmation email for user {UserId}.", user.Id);
                ModelState.AddModelError(
                    string.Empty,
                    "We could not send the confirmation email. Please try again later.");
                return View(model);
            }
        }

        return View("ResendConfirmationSent");
    }

    [Authorize]
    [HttpGet("change-password")]
    public IActionResult ChangePassword() => View(new ChangePasswordViewModel());

    [Authorize]
    [HttpPost("change-password")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("authentication")]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await AccountUsers.GetUserAsync(User);
        if (user is null || user.DeletedAt is not null || !user.IsInteractiveAccount)
        {
            await AccountSignIn.SignOutAsync();
            return RedirectToAction(nameof(Login));
        }

        var result = await AccountUsers.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }

            return View(model);
        }

        await AccountSignIn.RefreshSignInAsync(user);
        TempData["AccountMessage"] = "Password changed.";
        return RedirectToAction("Index");
    }

    [Authorize]
    [HttpPost("logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await AccountSignIn.SignOutAsync();
        return Redirect("/");
    }

    [AllowAnonymous]
    [HttpGet("access-denied")]
    public IActionResult AccessDenied() => View();

    private string? NormalizeReturnUrl(string? returnUrl) =>
        !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? returnUrl
            : null;
}
