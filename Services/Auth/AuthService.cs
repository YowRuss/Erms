using Erms.Data;
using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Services.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Erms.Services.Auth;

public enum LoginOutcome
{
    Success,
    MustChangePassword,
    InvalidCredentials,
    Inactive,
}

public sealed record LoginResult(LoginOutcome Outcome, UserSessionState? User = null);

public interface IAuthService
{
    Task<LoginResult> AuthenticateAsync(string login, string password, CancellationToken ct = default);

    /// <summary>
    /// Changes the password. When <paramref name="requireCurrentPassword"/> is false the caller has
    /// already proven identity (forced change right after login, carried by the pending cookie).
    /// </summary>
    Task<ServiceResult<UserSessionState>> ChangePasswordAsync(
        int userId, string? currentPassword, string newPassword, bool requireCurrentPassword, CancellationToken ct = default);

    Task<UserSessionState?> GetSessionStateAsync(int userId, CancellationToken ct = default);

    /// <summary>Finds an account by username/ID number, or by e-mail when the input contains '@'.</summary>
    Task<User?> FindByLoginAsync(string login, CancellationToken ct = default);
}

public sealed class AuthService(
    ErmsDbContext db,
    IPasswordHasher<User> hasher,
    IAppClock clock,
    ILogger<AuthService> logger) : IAuthService
{
    // Hash of a random string, verified when the login is unknown so response time does not
    // reveal which usernames exist.
    private static readonly Lazy<string> DummyHash =
        new(() => new PasswordHasher<User>().HashPassword(new User(), Guid.NewGuid().ToString()));

    public async Task<LoginResult> AuthenticateAsync(string login, string password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(login) || string.IsNullOrEmpty(password))
        {
            return new LoginResult(LoginOutcome.InvalidCredentials);
        }

        var user = await FindByLoginAsync(login, ct);
        if (user is null)
        {
            hasher.VerifyHashedPassword(new User(), DummyHash.Value, password);
            return new LoginResult(LoginOutcome.InvalidCredentials);
        }

        var verification = hasher.VerifyHashedPassword(user, user.Password, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            return new LoginResult(LoginOutcome.InvalidCredentials);
        }

        // Only reveal deactivation to someone who knows the password.
        if (user.Status != UserStatuses.Active)
        {
            logger.LogInformation("Login refused for deactivated account {UserId}", user.Id);
            return new LoginResult(LoginOutcome.Inactive);
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.Password = hasher.HashPassword(user, password);
            await db.SaveChangesAsync(ct);
        }

        var state = UserSessionState.From(user);
        return new LoginResult(user.MustChangePassword ? LoginOutcome.MustChangePassword : LoginOutcome.Success, state);
    }

    public async Task<ServiceResult<UserSessionState>> ChangePasswordAsync(
        int userId, string? currentPassword, string newPassword, bool requireCurrentPassword, CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || user.Status != UserStatuses.Active)
        {
            return ServiceResult<UserSessionState>.Fail("This account is not available. Contact HR.");
        }

        if (requireCurrentPassword &&
            (string.IsNullOrEmpty(currentPassword) ||
             hasher.VerifyHashedPassword(user, user.Password, currentPassword) == PasswordVerificationResult.Failed))
        {
            return ServiceResult<UserSessionState>.Fail("Current password is incorrect.", "CurrentPassword");
        }

        var errors = PasswordPolicy.Validate(newPassword, user.Username, "NewPassword").ToList();
        if (errors.Count > 0)
        {
            return ServiceResult<UserSessionState>.Fail(errors);
        }

        if (hasher.VerifyHashedPassword(user, user.Password, newPassword) != PasswordVerificationResult.Failed)
        {
            return ServiceResult<UserSessionState>.Fail("Choose a password different from your current one.", "NewPassword");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        user.Password = hasher.HashPassword(user, newPassword);
        user.MustChangePassword = false;
        user.SecurityStamp = User.NewSecurityStamp(); // signs out every other session

        // Outstanding reset links stop working once the password changes.
        var openTokens = await db.PasswordResetTokens
            .Where(t => t.UserId == userId && t.UsedAt == null)
            .ToListAsync(ct);
        var now = clock.UtcNow;
        openTokens.ForEach(t => t.UsedAt = now);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        logger.LogInformation("Password changed for user {UserId}", userId);
        return ServiceResult<UserSessionState>.Ok(UserSessionState.From(user), "Your password has been changed.");
    }

    public Task<UserSessionState?> GetSessionStateAsync(int userId, CancellationToken ct = default) =>
        db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserSessionState(
                u.Id, u.Username, u.FirstName, u.MiddleName, u.LastName, u.Suffix,
                u.RoleId, u.EmployeeType, u.Status, u.MustChangePassword, u.SecurityStamp))
            .FirstOrDefaultAsync(ct);

    public Task<User?> FindByLoginAsync(string login, CancellationToken ct = default)
    {
        var key = login.Trim();
        if (key.Contains('@'))
        {
            var email = key.ToLowerInvariant();
            return db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
        }

        return db.Users.FirstOrDefaultAsync(u => u.Username == key, ct);
    }
}
