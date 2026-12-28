using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Toolsemble.Identity;

namespace Toolsemble.Web.Identity;

internal static class OwnerProvisioning
{
    /// <summary>Explicit local command for installing a first owner. The credentials
    /// are supplied through the administrator's environment, never a seed file or log.</summary>
    public static async Task ProvisionAsync(IServiceProvider services)
    {
        var email = Environment.GetEnvironmentVariable("TOOLSEMBLE_OWNER_EMAIL")?.Trim();
        var password = Environment.GetEnvironmentVariable("TOOLSEMBLE_OWNER_PASSWORD");
        var name = Environment.GetEnvironmentVariable("TOOLSEMBLE_OWNER_DISPLAY_NAME")?.Trim();
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(name)
            || name.Length > FrameworkAccountLimits.DisplayNameMaxLength)
            throw new InvalidOperationException("Set TOOLSEMBLE_OWNER_EMAIL, TOOLSEMBLE_OWNER_PASSWORD and TOOLSEMBLE_OWNER_DISPLAY_NAME.");

        var users = services.GetRequiredService<UserManager<TemplateAccount>>();
        var roles = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var context = services.GetRequiredService<TemplateIdentityDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync();
        if (await roles.RoleExistsAsync(FrameworkAccountRoles.Owner)
            && (await users.GetUsersInRoleAsync(FrameworkAccountRoles.Owner)).Count > 0)
            throw new InvalidOperationException("An owner already exists. Initial owner provisioning is disabled.");
        if (await users.FindByEmailAsync(email) is not null)
            throw new InvalidOperationException("The requested email already belongs to an account; provisioning does not promote it.");

        var owner = new TemplateAccount { Id = Guid.NewGuid(), Email = email, UserName = email,
            DisplayName = name, EmailConfirmed = true };
        RequireSuccess(await users.CreateAsync(owner, password), "Could not create the owner.");
        if (!await roles.RoleExistsAsync(FrameworkAccountRoles.Owner))
            RequireSuccess(await roles.CreateAsync(new IdentityRole<Guid>(FrameworkAccountRoles.Owner) { Id = Guid.NewGuid() }), "Could not create the Owner role.");
        RequireSuccess(await users.AddToRoleAsync(owner, FrameworkAccountRoles.Owner), "Could not assign the Owner role.");
        await transaction.CommitAsync();
    }

    private static void RequireSuccess(IdentityResult result, string message)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(message + " " + string.Join(" ", result.Errors.Select(error => error.Description)));
    }
}
