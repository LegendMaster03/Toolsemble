using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Toolsemble.Core.Modes;
using Toolsemble.Identity;
using Toolsemble.Web.Identity;

namespace Toolsemble.Web.Hosting;

/// <summary>Composes standard ASP.NET Identity without a default credential, global
/// registration entitlement, or trusted development surface.</summary>
internal static class BlankIdentityRegistration
{
    public static IServiceCollection AddBlankIdentity(this IServiceCollection services,
        IConfiguration configuration, IWebHostEnvironment environment)
    {
        services.AddDataProtection().SetApplicationName(environment.ApplicationName)
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(environment.ContentRootPath, "Data", "keys")));
        services.AddDbContext<TemplateIdentityDbContext>(options => options.UseSqlite(
            $"Data Source={Path.Combine(environment.ContentRootPath, "Data", "identity.db")}"));
        services.AddIdentity<TemplateAccount, IdentityRole<Guid>>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.SignIn.RequireConfirmedAccount = true;
            options.Password.RequiredLength = 12;
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        })
        .AddEntityFrameworkStores<TemplateIdentityDbContext>()
        .AddDefaultTokenProviders()
        .AddSignInManager<InteractiveAccountSignInManager<TemplateAccount>>()
        .AddClaimsPrincipalFactory<FrameworkAccountClaimsPrincipalFactory<TemplateAccount>>();
        services.AddFrameworkAccountDeletion<TemplateAccount, TemplateIdentityDbContext>();
        services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromHours(24));
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "toolsemble.auth";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.LoginPath = "/account/login";
            options.AccessDeniedPath = "/account/access-denied";
            options.ExpireTimeSpan = TimeSpan.FromHours(12);
            options.SlidingExpiration = true;
        });

        // Owner/Admin/Dev assignments never become public trusted authority in the
        // starter. Safe inherited normal-mode Editor roles remain available.
        services.AddTransient<IClaimsTransformation>(provider => new PublicPrivilegeClaimsTransformation(
            provider.GetRequiredService<IHttpContextAccessor>(), _ => false,
            () => provider.GetRequiredService<IReadOnlyList<SiteModeDefinition>>().Select(mode => mode.Id),
            provider.GetRequiredService<FrameworkRoleHierarchy>(), provider.GetRequiredService<ScopedRolePolicy>()));
        services.Configure<AccountEmailOptions>(configuration.GetSection(AccountEmailOptions.SectionName));
        services.Configure<AccountConfirmationOptions>(configuration.GetSection("Accounts"));
        services.AddScoped<IAccountEmailSender, SmtpAccountEmailSender>();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("authentication", context => RateLimitPartition.GetSlidingWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = 10, Window = TimeSpan.FromMinutes(5), SegmentsPerWindow = 5, QueueLimit = 0
                }));
        });
        return services;
    }
}
