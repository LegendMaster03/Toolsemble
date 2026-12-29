using Toolsemble.Web.Identity;
using Microsoft.EntityFrameworkCore;
using Toolsemble.Content.Storage;
using Toolsemble.Core.Hosting;
using Toolsemble.Tools;
using Toolsemble.Tools.Hosting;
using Toolsemble.Web.Hosting;

var initializeOwner = args.Contains("--initialize-owner", StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(arg => arg != "--initialize-owner").ToArray());
builder.Services.AddBlankToolsembleHost(builder.Configuration, builder.Environment.ContentRootPath);
builder.Services.AddBlankIdentity(builder.Configuration, builder.Environment);

var app = builder.Build();
await app.Services.GetRequiredService<IContentStorageInitializer>().InitializeAsync();
await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<TemplateIdentityDbContext>().Database.EnsureCreatedAsync();
    if (initializeOwner)
    {
        await OwnerProvisioning.ProvisionAsync(scope.ServiceProvider);
        Console.WriteLine("Initial owner created.");
        return;
    }
}

// The normal mode is resolved from configured host bindings. No trusted preview,
// identity provider, content source or external service is enabled by default.
app.UseMiddleware<ServerTimingMiddleware>();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseMiddleware<ToolApplicationAccessMiddleware>();
app.UseMiddleware<ToolProxyRequestBodyLimitMiddleware>();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));
app.Run();
