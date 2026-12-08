using System.Security.Claims;
using Erms.Data;
using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Services.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Erms.Services.Auth;

/// <summary>The slice of a Users row the auth cookie depends on.</summary>
public sealed record UserSessionState(
    int Id,
    string Username,
    string FirstName,
    string? MiddleName,
    string LastName,
    string? Suffix,
    int RoleId,
    int EmployeeType,
    string Status,
    bool MustChangePassword,
    string SecurityStamp)
{
    public bool IsActive => Status == UserStatuses.Active;
    public string RoleName => RoleNames.FromRoleId(RoleId);
    public string RoleLabel => RoleLabels.For(RoleId, EmployeeType);
    public string FullName => NameText.FullName(FirstName, MiddleName, LastName, Suffix);

    public static UserSessionState From(User u) => new(
        u.Id, u.Username, u.FirstName, u.MiddleName, u.LastName, u.Suffix,
        u.RoleId, u.EmployeeType, u.Status, u.MustChangePassword, u.SecurityStamp);
}

public static class ClaimsFactory
{
    public static ClaimsPrincipal Create(UserSessionState s, string scheme)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, s.Id.ToString()),
            new(ClaimTypes.Name, s.Username),
            new(ClaimTypes.GivenName, s.FirstName),
            new(ClaimTypes.Surname, s.LastName),
            new(ClaimTypes.Role, s.RoleName),
            new(ErmsClaims.FullName, s.FullName),
            new(ErmsClaims.RoleId, s.RoleId.ToString()),
            new(ErmsClaims.EmployeeType, s.EmployeeType.ToString()),
            new(ErmsClaims.RoleLabel, s.RoleLabel),
            new(ErmsClaims.SecurityStamp, s.SecurityStamp),
        };

        return new ClaimsPrincipal(new ClaimsIdentity(claims, scheme, ClaimTypes.Name, ClaimTypes.Role));
    }

    /// <summary>Principal for the pending-password-change cookie: the UserId and nothing else.</summary>
    public static ClaimsPrincipal CreatePending(int userId) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], AuthSchemes.PendingPasswordChange));

    /// <summary>True when role, employee type or name changed since the cookie was issued.</summary>
    public static bool IsStale(ClaimsPrincipal principal, UserSessionState s) =>
        principal.FindFirstValue(ErmsClaims.RoleId) != s.RoleId.ToString()
        || principal.FindFirstValue(ErmsClaims.EmployeeType) != s.EmployeeType.ToString()
        || principal.FindFirstValue(ErmsClaims.FullName) != s.FullName
        || principal.FindFirstValue(ClaimTypes.Name) != s.Username;
}

/// <summary>
/// Per-request lookup of the user's live state, cached briefly. Entries are evicted the moment a
/// Users row changes (see DataChangeNotifier), so deactivation or a password reset takes effect on
/// the user's next request.
/// </summary>
public interface IUserSessionStore
{
    Task<UserSessionState?> GetAsync(int userId, CancellationToken ct = default);
}

public sealed class UserSessionStore(ErmsDbContext db, IMemoryCache cache) : IUserSessionStore
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);

    public async Task<UserSessionState?> GetAsync(int userId, CancellationToken ct = default)
    {
        var key = CacheKeys.UserSession(userId);
        if (cache.TryGetValue(key, out UserSessionState? cached))
        {
            return cached;
        }

        var state = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserSessionState(
                u.Id, u.Username, u.FirstName, u.MiddleName, u.LastName, u.Suffix,
                u.RoleId, u.EmployeeType, u.Status, u.MustChangePassword, u.SecurityStamp))
            .FirstOrDefaultAsync(ct);

        if (state is not null)
        {
            cache.Set(key, state, Ttl);
        }

        return state;
    }
}

public static class PasswordPolicy
{
    public const int MinimumLength = 8;

    public static IEnumerable<FieldError> Validate(string? password, string? username, string field)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinimumLength)
        {
            yield return new FieldError(field, $"Password must be at least {MinimumLength} characters.");
            yield break;
        }

        if (password.Length > 128)
        {
            yield return new FieldError(field, "Password must be 128 characters or fewer.");
        }

        if (!string.IsNullOrEmpty(username) && password.Equals(username, StringComparison.OrdinalIgnoreCase))
        {
            yield return new FieldError(field, "Password cannot be the same as your username.");
        }
    }
}
