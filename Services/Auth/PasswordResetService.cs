using System.Net;
using System.Security.Cryptography;
using System.Text;
using Erms.Data;
using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Services.Common;
using Erms.Services.Email;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Erms.Services.Auth;

public interface IPasswordResetService
{
    /// <summary>
    /// Emails a single-use reset link if the account exists, is active and has an address.
    /// Always completes silently so the caller cannot learn whether the account exists.
    /// </summary>
    Task RequestResetAsync(string login, Func<string, string> buildResetUrl, string? requestIp, CancellationToken ct = default);

    Task<bool> IsTokenValidAsync(string? token, CancellationToken ct = default);

    Task<ServiceResult> ResetPasswordAsync(string? token, string newPassword, CancellationToken ct = default);
}

public sealed class PasswordResetService(
    ErmsDbContext db,
    IAuthService auth,
    IPasswordHasher<User> hasher,
    IEmailSender email,
    IAppClock clock,
    IOptions<SecurityOptions> securityOptions,
    IOptions<AppOptions> appOptions,
    ILogger<PasswordResetService> logger) : IPasswordResetService
{
    private const string InvalidLinkMessage = "This reset link is invalid or has expired. Request a new one.";

    public async Task RequestResetAsync(string login, Func<string, string> buildResetUrl, string? requestIp, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(login))
        {
            return;
        }

        var user = await auth.FindByLoginAsync(login, ct);
        if (user is null || user.Status != UserStatuses.Active)
        {
            return;
        }

        var recipient = !string.IsNullOrWhiteSpace(user.RecoveryEmail) ? user.RecoveryEmail : user.Email;
        if (string.IsNullOrWhiteSpace(recipient))
        {
            logger.LogWarning("Password reset requested for user {UserId} but no e-mail address is on file", user.Id);
            return;
        }

        var now = clock.UtcNow;
        var lifetime = TimeSpan.FromMinutes(Math.Max(5, securityOptions.Value.PasswordResetTokenMinutes));

        // Only the newest link works: retire any earlier unused token.
        var previous = await db.PasswordResetTokens
            .Where(t => t.UserId == user.Id && t.UsedAt == null)
            .ToListAsync(ct);
        previous.ForEach(t => t.UsedAt = now);

        var rawToken = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        db.PasswordResetTokens.Add(new PasswordResetToken
        {
            UserId = user.Id,
            TokenHash = Hash(rawToken),
            CreatedAt = now,
            ExpiresAt = now.Add(lifetime),
            RequestIp = requestIp,
        });
        await db.SaveChangesAsync(ct);

        var url = buildResetUrl(rawToken);
        var name = WebUtility.HtmlEncode(user.FirstName);
        var app = WebUtility.HtmlEncode(appOptions.Value.Name);
        var minutes = (int)lifetime.TotalMinutes;

        await email.QueueAsync(new EmailMessage(
            recipient,
            $"{appOptions.Value.Name}: reset your password",
            $"""
             <p>Hello {name},</p>
             <p>We received a request to reset your {app} password. This link works once and expires in {minutes} minutes:</p>
             <p><a href="{WebUtility.HtmlEncode(url)}">Reset my password</a></p>
             <p>If you did not ask for this, you can ignore this e-mail; your password will not change.</p>
             """,
            $"""
             Hello {user.FirstName},

             Reset your {appOptions.Value.Name} password (single use, expires in {minutes} minutes):
             {url}

             If you did not ask for this, ignore this e-mail.
             """), ct);

        logger.LogInformation("Password reset link issued for user {UserId}", user.Id);
    }

    public async Task<bool> IsTokenValidAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var hash = Hash(token);
        var now = clock.UtcNow;
        return await db.PasswordResetTokens.AnyAsync(
            t => t.TokenHash == hash && t.UsedAt == null && t.ExpiresAt > now && t.User!.Status == UserStatuses.Active, ct);
    }

    public async Task<ServiceResult> ResetPasswordAsync(string? token, string newPassword, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return ServiceResult.Fail(InvalidLinkMessage);
        }

        var hash = Hash(token);
        var now = clock.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var record = await db.PasswordResetTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (record?.User is null || record.UsedAt is not null || record.ExpiresAt <= now
            || record.User.Status != UserStatuses.Active)
        {
            return ServiceResult.Fail(InvalidLinkMessage);
        }

        var user = record.User;
        var errors = PasswordPolicy.Validate(newPassword, user.Username, "NewPassword").ToList();
        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors);
        }

        user.Password = hasher.HashPassword(user, newPassword);
        user.MustChangePassword = false;
        user.SecurityStamp = User.NewSecurityStamp();

        var openTokens = await db.PasswordResetTokens
            .Where(t => t.UserId == user.Id && t.UsedAt == null)
            .ToListAsync(ct);
        openTokens.ForEach(t => t.UsedAt = now);
        record.UsedAt = now;

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        logger.LogInformation("Password reset completed for user {UserId}", user.Id);
        return ServiceResult.Ok("Your password has been reset. You can now sign in.");
    }

    private static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
