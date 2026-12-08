using System.Security.Cryptography;
using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Erms.Data;

/// <summary>
/// Startup bootstrap: optionally applies migrations, then makes sure one Admin account exists.
/// Reference rows (countries, settings, announcement/event types) come from HasData in the migration.
/// </summary>
public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Erms.DbSeeder");
        var db = sp.GetRequiredService<ErmsDbContext>();
        var dbOptions = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value;

        try
        {
            if (!await db.Database.CanConnectAsync(ct))
            {
                logger.LogWarning("Cannot connect to MySQL. Check ConnectionStrings:ErmsDb, then run Update-Database.");
                return;
            }

            var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
            if (pending.Count > 0)
            {
                if (!dbOptions.AutoMigrate)
                {
                    logger.LogWarning(
                        "{Count} pending migration(s): {Migrations}. Run Update-Database in the Package Manager Console.",
                        pending.Count, string.Join(", ", pending));
                    return;
                }

                logger.LogInformation("Applying {Count} pending migration(s)", pending.Count);
                await db.Database.MigrateAsync(ct);
            }

            await EnsureAdminAsync(sp, db, logger, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Database bootstrap failed. Has the InitialCreate migration been applied (Update-Database)?");
        }
    }

    private static async Task EnsureAdminAsync(IServiceProvider sp, ErmsDbContext db, ILogger logger, CancellationToken ct)
    {
        if (await db.Users.AnyAsync(u => u.RoleId == RoleIds.Admin, ct))
        {
            return;
        }

        var seed = sp.GetRequiredService<IOptions<SeedOptions>>().Value;
        var hasher = sp.GetRequiredService<IPasswordHasher<User>>();

        var password = seed.AdminPassword;
        var generated = string.IsNullOrWhiteSpace(password);
        if (generated)
        {
            password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(12)).Replace('+', 'x').Replace('/', 'y');
        }

        var admin = new User
        {
            Username = seed.AdminUsername.Trim(),
            FirstName = "SYSTEM",
            LastName = "ADMINISTRATOR",
            Email = string.IsNullOrWhiteSpace(seed.AdminEmail) ? null : seed.AdminEmail.Trim().ToLowerInvariant(),
            RoleId = RoleIds.Admin,
            EmployeeType = EmployeeTypes.NonTeaching,
            Status = UserStatuses.Active,
            MustChangePassword = true,
        };
        admin.Password = hasher.HashPassword(admin, password!);

        db.Users.Add(admin);
        await db.SaveChangesAsync(ct);

        if (generated)
        {
            logger.LogWarning(
                "Created first Admin account '{Username}' with one-time password: {Password}  (you must change it at first sign-in)",
                admin.Username, password);
        }
        else
        {
            logger.LogInformation("Created first Admin account '{Username}' from Seed settings", admin.Username);
        }
    }
}
