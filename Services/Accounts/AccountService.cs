using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Erms.Data;
using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Auth;
using Erms.Services.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Erms.Services.Accounts;

public sealed record AccountListItem(
    int Id,
    string Username,
    string FullName,
    string RoleLabel,
    string? PositionName,
    string Status,
    string? PdsStatus,
    bool MustChangePassword,
    DateTime CreatedAt);

public sealed record RoleOption(int RoleId, string Label, string Description);

public sealed record PositionOption(int Id, string Name, string Category, int SalaryGrade);

public sealed record AccountFormOptions(
    IReadOnlyList<RoleOption> Roles,
    IReadOnlyList<PositionOption> Positions,
    IReadOnlyList<LookupOption> LearningAreas);

public sealed record LookupOption(int Id, string Name);

public sealed record CreatedAccount(int UserId, string Username, string FullName, string RoleLabel, string TemporaryPassword);

public interface IAccountService
{
    /// <summary>Admin may create Admin, HR and Employee accounts; HR may create Employee accounts only.</summary>
    IReadOnlyList<RoleOption> CreatableRoles(int actorRoleId);

    Task<AccountFormOptions> GetFormOptionsAsync(int actorRoleId, CancellationToken ct = default);

    Task<PagedResult<AccountListItem>> SearchAsync(UserQuery query, int pageSize, CancellationToken ct = default);

    Task<IReadOnlyDictionary<string, int>> GetTabCountsAsync(CancellationToken ct = default);

    /// <summary>
    /// Creates the account in ONE transaction: Users row (MustChangePassword = true), a Draft
    /// PdsPersonalInfo (birthdate 2000-01-01, sex 0, uppercase names) and an empty LeaveCreditBalances row.
    /// </summary>
    Task<ServiceResult<CreatedAccount>> CreateAsync(CreateAccountInputModel input, int actorRoleId, CancellationToken ct = default);

    /// <summary>
    /// The two things a user may change about their own account: where a password reset is sent, and
    /// who to call in an emergency. Everything else on the account stays with HR.
    /// </summary>
    Task<ServiceResult> UpdateOwnAccountAsync(int userId, OwnAccountForm form, CancellationToken ct = default);
}

public sealed partial class AccountService(
    ErmsDbContext db,
    IPasswordHasher<User> hasher,
    IAppClock clock,
    ILogger<AccountService> logger) : IAccountService
{
    public static class Tabs
    {
        public const string All = "all";
        public const string Staff = "staff";
        public const string Teaching = "teaching";
        public const string NonTeaching = "nonteaching";
        public const string Inactive = "inactive";
    }

    private static readonly RoleOption EmployeeRole = new(RoleIds.Employee, "Employee",
        "Teaching (EMP-T) or Non-Teaching (EMP-NT), set by the position's category.");
    private static readonly RoleOption HrRole = new(RoleIds.Hr, "HR", "Manages employee records, leave and reports.");
    private static readonly RoleOption AdminRole = new(RoleIds.Admin, "Admin", "Full access, including creating HR and Admin accounts.");

    public IReadOnlyList<RoleOption> CreatableRoles(int actorRoleId) => actorRoleId == RoleIds.Admin
        ? [EmployeeRole, HrRole, AdminRole]
        : actorRoleId == RoleIds.Hr ? [EmployeeRole] : [];

    public async Task<AccountFormOptions> GetFormOptionsAsync(int actorRoleId, CancellationToken ct = default)
    {
        var positions = await db.Positions.AsNoTracking()
            .OrderBy(p => p.Category).ThenBy(p => p.PositionName)
            .Select(p => new PositionOption(p.Id, p.PositionName, p.Category, p.SalaryGrade))
            .ToListAsync(ct);
        var areas = await db.LearningAreas.AsNoTracking()
            .OrderBy(l => l.Name)
            .Select(l => new LookupOption(l.Id, l.Name))
            .ToListAsync(ct);
        return new AccountFormOptions(CreatableRoles(actorRoleId), positions, areas);
    }

    public async Task<PagedResult<AccountListItem>> SearchAsync(UserQuery query, int pageSize, CancellationToken ct = default)
    {
        var q = ApplyTab(db.Users.AsNoTracking(), query.Tab);

        // Every word must match some name part, the username or the e-mail.
        var search = NameText.Clean(query.Search);
        if (search is not null)
        {
            foreach (var term in search.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5))
            {
                q = q.Where(u => u.FirstName.Contains(term) || u.LastName.Contains(term)
                    || (u.MiddleName != null && u.MiddleName.Contains(term))
                    || u.Username.Contains(term)
                    || (u.Email != null && u.Email.Contains(term)));
            }
        }

        var total = await q.CountAsync(ct);
        var page = Math.Min(PagedResult<AccountListItem>.ClampPage(query.Page), Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));

        var rows = await q
            .OrderBy(u => u.LastName).ThenBy(u => u.FirstName).ThenBy(u => u.Username)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(u => new
            {
                u.Id,
                u.Username,
                u.FirstName,
                u.MiddleName,
                u.LastName,
                u.Suffix,
                u.RoleId,
                u.EmployeeType,
                PositionName = u.Position != null ? u.Position.PositionName : null,
                u.Status,
                PdsStatus = u.PdsPersonalInfo != null ? u.PdsPersonalInfo.Status : null,
                u.MustChangePassword,
                u.CreatedAt,
            })
            .ToListAsync(ct);

        var items = rows.Select(r => new AccountListItem(
            r.Id, r.Username, NameText.FullName(r.FirstName, r.MiddleName, r.LastName, r.Suffix),
            RoleLabels.For(r.RoleId, r.EmployeeType), r.PositionName, r.Status, r.PdsStatus, r.MustChangePassword, r.CreatedAt)).ToList();

        return new PagedResult<AccountListItem> { Items = items, Page = page, PageSize = pageSize, TotalCount = total };
    }

    public async Task<IReadOnlyDictionary<string, int>> GetTabCountsAsync(CancellationToken ct = default)
    {
        var users = db.Users.AsNoTracking();
        return new Dictionary<string, int>
        {
            [Tabs.All] = await users.CountAsync(ct),
            [Tabs.Staff] = await ApplyTab(users, Tabs.Staff).CountAsync(ct),
            [Tabs.Teaching] = await ApplyTab(users, Tabs.Teaching).CountAsync(ct),
            [Tabs.NonTeaching] = await ApplyTab(users, Tabs.NonTeaching).CountAsync(ct),
            [Tabs.Inactive] = await ApplyTab(users, Tabs.Inactive).CountAsync(ct),
        };
    }

    public async Task<ServiceResult<CreatedAccount>> CreateAsync(CreateAccountInputModel input, int actorRoleId, CancellationToken ct = default)
    {
        var errors = new List<FieldError>();

        if (!CreatableRoles(actorRoleId).Any(r => r.RoleId == input.RoleId))
        {
            errors.Add(new FieldError(nameof(input.RoleId),
                actorRoleId == RoleIds.Hr ? "HR can create Employee accounts only. Ask an Admin for HR or Admin accounts."
                                          : "Choose a valid account type."));
        }

        var username = (input.Username ?? string.Empty).Trim();
        if (!UsernamePattern().IsMatch(username))
        {
            errors.Add(new FieldError(nameof(input.Username),
                "Use 3-50 letters, digits, dots, dashes or underscores, starting with a letter or digit (no spaces or @)."));
        }

        var first = NameText.ToUpperName(input.FirstName);
        var middle = NameText.ToUpperName(input.MiddleName);
        var last = NameText.ToUpperName(input.LastName);
        var suffix = NameText.ToUpperName(input.Suffix);
        if (first is null) errors.Add(new FieldError(nameof(input.FirstName), "First name is required."));
        if (last is null) errors.Add(new FieldError(nameof(input.LastName), "Last name is required."));

        var email = NormalizeEmail(input.Email, nameof(input.Email), errors);
        var recoveryEmail = NormalizeEmail(input.RecoveryEmail, nameof(input.RecoveryEmail), errors);

        var generated = string.IsNullOrWhiteSpace(input.TemporaryPassword);
        var password = generated ? GenerateTemporaryPassword() : input.TemporaryPassword!;
        if (!generated)
        {
            errors.AddRange(PasswordPolicy.Validate(password, username, nameof(input.TemporaryPassword)));
        }

        var employeeType = EmployeeTypes.NonTeaching;
        if (input.PositionId is int positionId)
        {
            var category = await db.Positions.AsNoTracking()
                .Where(p => p.Id == positionId).Select(p => p.Category).FirstOrDefaultAsync(ct);
            if (category is null)
            {
                errors.Add(new FieldError(nameof(input.PositionId), "That position no longer exists. Pick another."));
            }
            else
            {
                employeeType = EmployeeTypes.FromCategory(category);
            }
        }
        else if (input.RoleId == RoleIds.Employee)
        {
            errors.Add(new FieldError(nameof(input.PositionId),
                "Choose the employee's position; it decides Teaching (EMP-T) or Non-Teaching (EMP-NT)."));
        }

        if (input.LearningAreaId is int areaId && !await db.LearningAreas.AnyAsync(l => l.Id == areaId, ct))
        {
            errors.Add(new FieldError(nameof(input.LearningAreaId), "That learning area no longer exists. Pick another."));
        }

        if (username.Length > 0 && await db.Users.AnyAsync(u => u.Username == username, ct))
        {
            errors.Add(new FieldError(nameof(input.Username), $"Username \"{username}\" is already taken."));
        }

        if (email is not null && await db.Users.AnyAsync(u => u.Email == email, ct))
        {
            errors.Add(new FieldError(nameof(input.Email), "Another account already uses this e-mail."));
        }

        if (errors.Count > 0)
        {
            return ServiceResult<CreatedAccount>.Fail(errors);
        }

        var user = new User
        {
            Username = username,
            FirstName = first!,
            MiddleName = middle,
            LastName = last!,
            Suffix = suffix,
            RoleId = input.RoleId,
            EmployeeType = employeeType,
            PositionId = input.PositionId,
            LearningAreaId = input.LearningAreaId,
            Email = email,
            RecoveryEmail = recoveryEmail,
            Status = UserStatuses.Active,
            StepIncrement = 1,
            MustChangePassword = true,
        };
        user.Password = hasher.HashPassword(user, password);

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            db.Users.Add(user);
            await db.SaveChangesAsync(ct);

            db.PdsPersonalInfo.Add(new PdsPersonalInfo
            {
                UserId = user.Id,
                FirstName = user.FirstName,
                MiddleName = user.MiddleName,
                LastName = user.LastName,
                NameExtension = user.Suffix,
                DateOfBirth = new DateOnly(2000, 1, 1),
                Sex = Sexes.Female,
                EmailAddress = email,
                Status = PdsStatuses.Draft,
            });

            db.LeaveCreditBalances.Add(new LeaveCreditBalance { UserId = user.Id, LastUpdatedAt = clock.UtcNow });

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // Lost a race on the unique Username/Email index.
            logger.LogWarning(ex, "Creating account {Username} failed", username);
            return ServiceResult<CreatedAccount>.Fail("The username or e-mail was just taken by another account. Try again.");
        }

        var label = RoleLabels.For(user.RoleId, user.EmployeeType);
        logger.LogInformation("Account {UserId} ({Username}, {Role}) created", user.Id, username, label);

        return ServiceResult<CreatedAccount>.Ok(
            new CreatedAccount(user.Id, username, NameText.FullName(user.FirstName, user.MiddleName, user.LastName, user.Suffix), label, password),
            $"Account created for {user.FirstName} {user.LastName}.");
    }

    public async Task<ServiceResult> UpdateOwnAccountAsync(int userId, OwnAccountForm form, CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return ServiceResult.Fail("That account no longer exists.");
        }

        var errors = new List<FieldError>();
        var recovery = NormalizeEmail(form.RecoveryEmail, "Account.RecoveryEmail", errors);

        var person = NameText.Clean(form.EmergencyContactPerson);
        if (person is { Length: > 150 })
        {
            errors.Add(new FieldError("Account.EmergencyContactPerson", "Keep the name to 150 characters or fewer."));
        }

        var number = NameText.Clean(form.EmergencyContactNumber);
        if (number is { Length: > 30 })
        {
            errors.Add(new FieldError("Account.EmergencyContactNumber", "Keep the number to 30 characters or fewer."));
        }

        // Half an emergency contact is no use to anyone who has to make the call.
        if (person is null && number is not null)
        {
            errors.Add(new FieldError("Account.EmergencyContactPerson", "Give the name as well as the number."));
        }
        else if (person is not null && number is null)
        {
            errors.Add(new FieldError("Account.EmergencyContactNumber", "Give the number as well as the name."));
        }

        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors);
        }

        user.RecoveryEmail = recovery;
        user.EmergencyContactPerson = person;
        user.EmergencyContactNumber = number;
        await db.SaveChangesAsync(ct);

        return ServiceResult.Ok(recovery is null
            ? "Saved. With no recovery e-mail, a password reset goes to your sign-in e-mail."
            : $"Saved. A password reset will be sent to {recovery}.");
    }

    private static IQueryable<User> ApplyTab(IQueryable<User> users, string? tab) => tab switch
    {
        Tabs.Staff => users.Where(u => u.RoleId != RoleIds.Employee && u.Status == UserStatuses.Active),
        Tabs.Teaching => users.Where(u => u.RoleId == RoleIds.Employee && u.EmployeeType == EmployeeTypes.Teaching && u.Status == UserStatuses.Active),
        Tabs.NonTeaching => users.Where(u => u.RoleId == RoleIds.Employee && u.EmployeeType == EmployeeTypes.NonTeaching && u.Status == UserStatuses.Active),
        Tabs.Inactive => users.Where(u => u.Status == UserStatuses.Inactive),
        _ => users,
    };

    private static string? NormalizeEmail(string? value, string field, List<FieldError> errors)
    {
        var email = value?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(email))
        {
            return null;
        }

        if (email.Length > 150 || !new EmailAddressAttribute().IsValid(email))
        {
            errors.Add(new FieldError(field, "Enter a valid e-mail address."));
        }

        return email;
    }

    /// <summary>12 characters without look-alikes (0/O, 1/l/I), always mixing upper, lower, digit and symbol.</summary>
    internal static string GenerateTemporaryPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnpqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "@#$%&*!?";
        const string all = upper + lower + digits + symbols;

        var chars = new List<char>
        {
            upper[RandomNumberGenerator.GetInt32(upper.Length)],
            lower[RandomNumberGenerator.GetInt32(lower.Length)],
            digits[RandomNumberGenerator.GetInt32(digits.Length)],
            symbols[RandomNumberGenerator.GetInt32(symbols.Length)],
        };
        while (chars.Count < 12)
        {
            chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);
        }

        // Fisher-Yates shuffle so the guaranteed characters are not always first.
        for (var i = chars.Count - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        return new string([.. chars]);
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{2,49}$")]
    private static partial Regex UsernamePattern();
}