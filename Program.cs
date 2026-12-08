using Erms.Data;
using Erms.Infrastructure;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddErmsOptions(builder.Configuration)
    .AddErmsDatabase(builder.Configuration)
    .AddErmsSecurity(builder.Configuration, builder.Environment)
    .AddErmsServices(builder.Configuration);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error/500");
    app.UseHsts();
}

app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseStatusCodePagesWithReExecute("/Error/{0}");
app.UseHttpsRedirection();

// Static assets are public and served before authentication, so they keep normal caching.
app.UseStaticFiles();

app.UseRouting();
app.UseRateLimiter();

app.UseAuthentication();
app.UseMiddleware<ForcePasswordChangeMiddleware>();
app.UseMiddleware<NoCacheForAuthenticatedMiddleware>();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

// Skip DB bootstrap when the EF tools (Add-Migration / Update-Database) build the host.
if (!EF.IsDesignTime)
{
    await DbSeeder.SeedAsync(app.Services);
}

app.Run();
