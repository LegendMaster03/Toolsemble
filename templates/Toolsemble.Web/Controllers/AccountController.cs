using System.Net;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Toolsemble.Identity;
using Toolsemble.Web.Identity;

namespace Toolsemble.Web.Controllers;

/// <summary>Blank project's human account UI, with optional verified-email registration.</summary>
[Route("account")]
public sealed class AccountController(UserManager<TemplateAccount> users, SignInManager<TemplateAccount> signIn,
    IAccountEmailSender sender, IOptions<AccountConfirmationOptions> confirmation,
    IOptions<AccountEmailOptions> email, FrameworkAccountDeletionService<TemplateAccount, TemplateIdentityDbContext> deletion,
    ILogger<AccountController> logger)
    : FrameworkAccountDeletionControllerBase<TemplateAccount, TemplateIdentityDbContext>(users, signIn, deletion, logger)
{
    protected override bool ConfirmationAvailable =>
        confirmation.Value.TryGetOrigin(out _) && !string.IsNullOrWhiteSpace(email.Value.SmtpHost);

    protected override bool RegistrationEnabled => confirmation.Value.AllowRegistration && ConfirmationAvailable;

    [Authorize]
    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        var account = await AccountUsers.GetUserAsync(User);
        if (account is null || !account.IsInteractiveAccount)
        {
            await AccountSignIn.SignOutAsync();
            return RedirectToAction(nameof(Login));
        }
        return View(new AccountProfileViewModel(account.Email ?? string.Empty, account.DisplayName));
    }

    [Authorize]
    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateProfile(string displayName)
    {
        var account = await AccountUsers.GetUserAsync(User);
        if (account is null || !account.IsInteractiveAccount)
            return RedirectToAction(nameof(Login));
        displayName = displayName?.Trim() ?? string.Empty;
        if (displayName.Length is 0 or > FrameworkAccountLimits.DisplayNameMaxLength)
        {
            ModelState.AddModelError(string.Empty, "Enter a display name of 1 to 80 characters.");
            return View("Index", new AccountProfileViewModel(account.Email ?? string.Empty, account.DisplayName));
        }
        account.DisplayName = displayName;
        var result = await AccountUsers.UpdateAsync(account);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors) ModelState.AddModelError(string.Empty, error.Description);
            return View("Index", new AccountProfileViewModel(account.Email ?? string.Empty, account.DisplayName));
        }
        await AccountSignIn.RefreshSignInAsync(account);
        TempData["AccountMessage"] = "Account updated.";
        return RedirectToAction(nameof(Index));
    }

    protected override async Task SendConfirmationEmailAsync(TemplateAccount account, CancellationToken cancellationToken)
    {
        if (!ConfirmationAvailable || !confirmation.Value.TryGetOrigin(out var origin))
            throw new InvalidOperationException("Account email is not configured.");
        var token = await AccountUsers.GenerateEmailConfirmationTokenAsync(account);
        var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var path = QueryHelpers.AddQueryString("/account/confirm-email", new Dictionary<string, string?>
        {
            ["userId"] = account.Id.ToString("D"), ["code"] = code
        });
        var url = new Uri(origin!, path).AbsoluteUri;
        var options = confirmation.Value;
        var markup = $"<p><a href='{WebUtility.HtmlEncode(url)}'>Confirm email</a></p>";
        var text = $"Confirm your account:{Environment.NewLine}{url}";
        await sender.SendAsync(new AccountEmailSenderIdentity(options.SenderDomain!, options.DisplayName),
            account.Email!, "Confirm your account", markup, text, cancellationToken);
    }
}
