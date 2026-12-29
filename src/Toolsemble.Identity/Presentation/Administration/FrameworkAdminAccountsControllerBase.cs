using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Toolsemble.Core.Modes;

namespace Toolsemble.Identity;

/// <summary>
/// Opt-in MVC account administration. Concrete hosts provide the route prefix,
/// views, normal-mode registry, and trusted AdminAccess policy. The abstract
/// controller neither registers an endpoint nor grants administrative authority.
/// Mutations retain the transactional persisted-role safeguards of the services.
/// </summary>
[Authorize(Policy = AuthorizationPolicies.AdminAccess)]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public abstract class FrameworkAdminAccountsControllerBase<TUser, TContext>(
    UserManager<TUser> users,
    SignInManager<TUser> signIn,
    IFrameworkScopedRoleStore<TUser> scopedRoles,
    ScopedRolePolicy scopedPolicy,
    FrameworkAccountDeletionService<TUser, TContext> deletion,
    FrameworkAccountAdministration<TUser, TContext> administration) : Controller
    where TUser : IdentityUser<Guid>, IFrameworkManagedAccount
    where TContext : IdentityDbContext<TUser, IdentityRole<Guid>, Guid>
{
    /// <summary>Only the installation's registered normal modes contribute role scopes.</summary>
    protected abstract IEnumerable<SiteModeDefinition> NormalModes { get; }

    protected virtual IActionResult ReturnToAccountLogin() => RedirectToAction("Login", "Account");
    protected virtual IActionResult ReturnToAccountProfile() => RedirectToAction("Index", "Account");

    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        var accountsInStore = (await users.Users.ToListAsync())
            .OrderByDescending(user => user.CreatedAt)
            .ToList();
        var accounts = new List<AdminAccountListItemViewModel>(accountsInStore.Count);

        foreach (var user in accountsInStore)
        {
            accounts.Add(new AdminAccountListItemViewModel
            {
                UserId = user.Id,
                DisplayName = user.DisplayName,
                Email = user.Email ?? string.Empty,
                EmailConfirmed = user.EmailConfirmed,
                CreatedAt = user.CreatedAt,
                DeletedAt = user.DeletedAt,
                LockoutEnd = user.LockoutEnd,
                GlobalRoles = (await users.GetRolesAsync(user)).OrderBy(role => role).ToList()
            });
        }

        return View(new AdminAccountListViewModel { Accounts = accounts });
    }

    [HttpGet("{userId:guid}")]
    public async Task<IActionResult> Details(Guid userId)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return NotFound();
        }

        return View(await BuildDetailsAsync(user));
    }

    [HttpPost("{userId:guid}/global-role")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> SetGlobalRole(Guid userId, string role, [BindRequired] bool enabled) =>
        ApplyAdministrationAsync(userId, actor => administration.SetGlobalRoleAsync(actor, userId, role, enabled));

    [HttpPost("{userId:guid}/scoped-role")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> SetScopedRole(Guid userId, string scope, string role, [BindRequired] bool enabled) =>
        ApplyAdministrationAsync(userId, actor => administration.SetScopedRoleAsync(actor, userId, scope, role, enabled));

    [HttpPost("{userId:guid}/lock")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Lock(Guid userId) =>
        ApplyAdministrationAsync(userId, actor => administration.LockAsync(actor, userId));

    [HttpPost("{userId:guid}/unlock")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Unlock(Guid userId) =>
        ApplyAdministrationAsync(userId, actor => administration.UnlockAsync(actor, userId));

    [HttpPost("{userId:guid}/invalidate-sessions")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> InvalidateSessions(Guid userId) =>
        ApplyAdministrationAsync(userId, actor => administration.InvalidateSessionsAsync(actor, userId));

    // Authorization and user navigation remain host-owned. The reusable service
    // checks persisted assignments and performs each mutation atomically.
    private async Task<IActionResult> ApplyAdministrationAsync(Guid userId,
        Func<TUser?, Task<AccountAdministrationOutcome>> operation)
    {
        if (!ModelState.IsValid) return BadRequest();
        var actor = await users.GetUserAsync(User);
        var result = await operation(actor);
        switch (result.Kind)
        {
            case AccountAdministrationOutcomeKind.InvalidRequest:
                return BadRequest();
            case AccountAdministrationOutcomeKind.NotFound:
                return NotFound();
            case AccountAdministrationOutcomeKind.Forbidden:
                return Forbid();
            case AccountAdministrationOutcomeKind.Rejected:
                TempData["AdminAccountError"] = result.Message;
                break;
            case AccountAdministrationOutcomeKind.Completed:
                if (result.Message is not null) TempData["AdminAccountMessage"] = result.Message;
                if (result.SessionAction == AccountAdministrationSessionAction.ReturnToLogin)
                    return ReturnToAccountLogin();
                if (actor is not null && (result.SessionAction is AccountAdministrationSessionAction.Refresh
                        or AccountAdministrationSessionAction.RefreshAndReturnToProfile))
                    await signIn.RefreshSignInAsync(actor);
                if (result.SessionAction == AccountAdministrationSessionAction.RefreshAndReturnToProfile)
                    return ReturnToAccountProfile();
                break;
            default:
                throw new InvalidOperationException("Unknown account administration outcome.");
        }
        return RedirectToAction(nameof(Details), new { userId });
    }

    [HttpPost("{userId:guid}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAccount(Guid userId)
    {
        var user = await FindMutableUserAsync(userId);
        if (user is null)
        {
            return NotFound();
        }

        // Trusted AdminAccess authorization above remains a host responsibility.
        // Reuse the same transactional cleanup and safeguards as self-service deletion.
        var actor = await users.GetUserAsync(User);
        var result = await deletion.DeleteAdministrativelyAsync(actor, user);
        if (result.Kind == AccountDeletionOutcomeKind.Forbidden)
            return Forbid();
        if (result.Kind == AccountDeletionOutcomeKind.InvalidAccount)
            return NotFound();
        if (result.Kind != AccountDeletionOutcomeKind.Completed)
        {
            TempData["AdminAccountError"] = result.Message;
            return RedirectToAction(nameof(Details), new { userId });
        }

        TempData["AdminAccountMessage"] = "Account deleted.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<AdminAccountDetailViewModel> BuildDetailsAsync(TUser user)
    {
        var availableScopedRoles = NormalModes
            .Where(mode => mode.SupportsScopedEditor)
            .Select(mode => new AdminAccountScope(mode.Id, mode.DisplayName, scopedPolicy.ForScope(mode.Id)))
            .ToArray();
        var assignedScopedRoles = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var scope in availableScopedRoles)
        {
            assignedScopedRoles[scope.Scope] = (await scopedRoles.GetRolesAsync(user, scope.Scope))
                .OrderBy(role => role)
                .ToList();
        }

        return new AdminAccountDetailViewModel
        {
            UserId = user.Id,
            DisplayName = user.DisplayName,
            Email = user.Email ?? string.Empty,
            EmailConfirmed = user.EmailConfirmed,
            CreatedAt = user.CreatedAt,
            DeletedAt = user.DeletedAt,
            LockoutEnd = user.LockoutEnd,
            IsCurrentUser = IsCurrentUser(user),
            GlobalRoles = (await users.GetRolesAsync(user)).OrderBy(role => role).ToList(),
            ScopedRoles = assignedScopedRoles,
            AvailableScopedRoles = availableScopedRoles
        };
    }

    private async Task<TUser?> FindMutableUserAsync(Guid userId)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        return user?.DeletedAt is null ? user : null;
    }

    private bool IsCurrentUser(TUser user) =>
        users.GetUserId(User) == user.Id.ToString();
}
