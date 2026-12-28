using Toolsemble.Core.Hosting;
using Toolsemble.Tools;
using Toolsemble.Tools.Hosting;
using Toolsemble.Web.Hosting;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddBlankToolsembleHost(builder.Configuration);

var app = builder.Build();

// The normal mode is resolved from configured host bindings. No trusted preview,
// identity provider, content source or external service is enabled by default.
app.UseMiddleware<ServerTimingMiddleware>();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseMiddleware<ToolApplicationAccessMiddleware>();
app.UseMiddleware<ToolProxyRequestBodyLimitMiddleware>();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));
app.Run();
