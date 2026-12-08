using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Threading.RateLimiting;
using Erms.Data;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Services;
using Erms.Services.Auth;
using Erms.Services.Email;
using Erms.Services.MasterData;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.WebEncoders;

namespace Erms.Infrastructure;

public static class ServiceRegistration
{
    public const string PasswordResetRateLimit = "password-reset";

    public static IServiceCollection AddErmsOptions(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<AppOptions>(config.GetSection(AppOptions.SectionName));
        services.Configure<SecurityOptions>(config.GetSection(SecurityOptions.SectionName));
        services.Configure<SmtpOptions>(config.GetSection(SmtpOptions.SectionName));
        services.Configure<SeedOptions>(config.GetSection(SeedOptions.SectionName));
        services.Configure<DatabaseOptions>(config.GetSection(DatabaseOptions.SectionName));
        services.Configure<Services.Pds.PdsExportOptions>(config.GetSection(Services.Pds.PdsExportOptions.Section));
        services.Configure<Services.Saln.SalnOptions>(config.GetSection(Services.Saln.SalnOptions.Section));
        services.Configure<Services.Staff.ServiceRecordOptions>(config.GetSection(Services.Staff.ServiceRecordOptions.Section));
        services.Configure<PsgcJsonOptions>(config.GetSection(PsgcJsonOptions.Section));
        // Leave and CTO take their options directly rather than through IOptions: they are read once per export.
        services.AddSingleton(config.GetSection("Leave").Get<Services.Leave.LeaveOptions>() ?? new());
        services.AddSingleton(config.GetSection("Cto").Get<Services.Cto.CtoOptions>() ?? new());
        services.AddScoped<Services.Common.IFormTemplateService, Services.Common.FormTemplateService>();
        services.AddScoped<Services.Salary.ISalaryService, Services.Salary.SalaryService>();
        services.AddScoped<Services.Salary.ISalaryMatrixService, Services.Salary.SalaryMatrixService>();
        services.AddSingleton<Services.Salary.StepIncrementScanner>();
        services.AddHostedService(sp => sp.GetRequiredService<Services.Salary.StepIncrementScanner>());
        return services;
    }

    public static IServiceCollection AddErmsDatabase(this IServiceCollection services, IConfiguration config)
    {
        var connectionString = config.GetConnectionString("ErmsDb")
            ?? throw new InvalidOperationException("Connection string 'ConnectionStrings:ErmsDb' is missing.");

        // A fixed server version keeps Add-Migration working without a live database (no AutoDetect).
        var dbOptions = config.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>() ?? new DatabaseOptions();
        var serverVersion = new MySqlServerVersion(Version.Parse(dbOptions.ServerVersion));

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ITableVersionStore, TableVersionStore>();
        services.AddSingleton<IDataChangeNotifier, DataChangeNotifier>();
        services.AddSingleton<TransactionNotificationInterceptor>();

        services.AddDbContext<ErmsDbContext>((sp, options) =>
        {
            options.UseMySql(connectionString, serverVersion, mysql => mysql.CommandTimeout(120));
            options.AddInterceptors(sp.GetRequiredService<TransactionNotificationInterceptor>());
        });

        return services;
    }

    public static IServiceCollection AddErmsSecurity(this IServiceCollection services, IConfiguration config, IWebHostEnvironment env)
    {
        var app = config.GetSection(AppOptions.SectionName).Get<AppOptions>() ?? new AppOptions();
        var security = config.GetSection(SecurityOptions.SectionName).Get<SecurityOptions>() ?? new SecurityOptions();
        var securePolicy = env.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

        services.AddScoped<ErmsCookieEvents>();

        services.AddAuthentication(AuthSchemes.Main)
            .AddCookie(AuthSchemes.Main, o =>
            {
                o.Cookie.Name = AuthSchemes.MainCookieName;
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = securePolicy;
                o.LoginPath = "/Account/Login";
                o.LogoutPath = "/Account/Logout";
                o.AccessDeniedPath = "/Account/AccessDenied";
                o.ExpireTimeSpan = TimeSpan.FromMinutes(Math.Max(5, app.SessionIdleTimeoutMinutes));
                o.SlidingExpiration = true;
                o.EventsType = typeof(ErmsCookieEvents);
            })
            .AddCookie(AuthSchemes.PendingPasswordChange, o =>
            {
                o.Cookie.Name = AuthSchemes.PendingCookieName;
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.SecurePolicy = securePolicy;
                o.LoginPath = "/Account/Login";
                o.ExpireTimeSpan = TimeSpan.FromMinutes(Math.Max(5, security.PendingPasswordChangeMinutes));
                o.SlidingExpiration = false;
            });

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder(AuthSchemes.Main).RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.HrOrAdmin, p => p.RequireRole(RoleNames.Hr, RoleNames.Admin))
            .AddPolicy(Policies.AdminOnly, p => p.RequireRole(RoleNames.Admin))
            .AddPolicy(Policies.Employee, p => p.RequireRole(RoleNames.Employee))
            .AddPolicy(Policies.TeachingEmployee, p => p
                .RequireRole(RoleNames.Employee)
                .RequireClaim(ErmsClaims.EmployeeType, EmployeeTypes.Teaching.ToString()));

        services.AddAntiforgery(o =>
        {
            o.HeaderName = "RequestVerificationToken";
            o.Cookie.Name = "Erms.Csrf";
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = securePolicy;
        });

        // Forgot-password e-mails: at most 5 requests per IP per 15 minutes.
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(PasswordResetRateLimit, ctx => RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(15), QueueLimit = 0 }));
        });

        // Honour X-Forwarded-For from a reverse proxy on the same host (IIS/nginx), so throttling sees the real client IP.
        services.Configure<ForwardedHeadersOptions>(o =>
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);

        return services;
    }

    public static IServiceCollection AddErmsServices(this IServiceCollection services, IConfiguration config)
    {
        services.AddMemoryCache();
        services.AddSingleton<IAppClock, AppClock>();
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddSingleton<ILoginThrottle, LoginThrottle>();

        // Auth
        services.AddScoped<IUserSessionStore, UserSessionStore>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();

        // Email: background queue + MailKit transport (log-only when Smtp:Host is empty)
        services.AddSingleton<EmailQueue>();
        services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<EmailQueue>());
        if (string.IsNullOrWhiteSpace(config[$"{SmtpOptions.SectionName}:Host"]))
        {
            services.AddSingleton<IEmailTransport, LogOnlyEmailTransport>();
        }
        else
        {
            services.AddSingleton<IEmailTransport, SmtpEmailTransport>();
        }

        services.AddHostedService<EmailDispatchService>();

        // Master data
        services.AddScoped<IPositionService, PositionService>();
        services.AddScoped<ILearningAreaService, LearningAreaService>();
        services.AddScoped<IHolidayService, HolidayService>();
        services.AddScoped<IReferenceDataService, ReferenceDataService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddHostedService<PsgcJsonSeeder>(); // loads Data/ph-json into the empty PSGC tables on first start

        // Accounts (Module 2)
        services.AddScoped<Services.Accounts.IAccountService, Services.Accounts.AccountService>();
        services.AddScoped<Services.Staff.IStaffDirectoryService, Services.Staff.StaffDirectoryService>();

        services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

        // Emit Ñ, é, etc. as-is in HTML instead of &#xD1; entities (names are Filipino/Spanish).
        services.Configure<WebEncoderOptions>(o => o.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));

        // Personal Data Sheet (Module 3)
        services.AddScoped<Services.Pds.IPdsService, Services.Pds.PdsService>();
        services.AddScoped<Services.Pds.IPdsExcelExporter, Services.Pds.PdsExcelExporter>();
        services.AddScoped<Services.Pds.IPdsPreviewService, Services.Pds.PdsPreviewService>();
        services.AddScoped<Services.Saln.ISalnService, Services.Saln.SalnService>();
        services.AddScoped<Services.Saln.ISalnWordExporter, Services.Saln.SalnWordExporter>();
        services.AddScoped<Services.Staff.IServiceRecordService, Services.Staff.ServiceRecordService>();
        services.AddScoped<Services.Staff.IServiceRecordExporter, Services.Staff.ServiceRecordExporter>();
        services.AddScoped<Services.Staff.IServiceRecordPreviewService, Services.Staff.ServiceRecordPreviewService>();
        // Module 6 (Leave, CS Form No. 6) and Module 7 (CTO, HRDS-PAD Form No. 08).
        services.AddSingleton<Services.Common.IFilledFormPreviewService, Services.Common.FilledFormPreviewService>();
        services.AddScoped<Services.Leave.ILeaveService, Services.Leave.LeaveService>();
        services.AddScoped<Services.Leave.LeaveExporter>();
        services.AddScoped<Services.Leave.LeavePrinter>();
        services.AddScoped<Services.Cto.ICtoService, Services.Cto.CtoService>();
        services.AddScoped<Services.Cto.CtoExporter>();
        services.AddScoped<Services.Cto.CtoPrinter>();

        return services;
    }
}
