using Erms.Data;
using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Erms.Services.Leave;
using Microsoft.EntityFrameworkCore;

namespace Erms.Services.Cto;

public interface ICtoService
{
    Task<CtoBalance> GetBalanceAsync(int userId, CancellationToken ct = default);
    Task<IReadOnlyList<CtoLedgerItem>> LedgerAsync(int userId, CancellationToken ct = default);

    Task<ServiceResult<int>> ApplyAsync(int userId, CtoForm form, CancellationToken ct = default);
    Task<PagedResult<CtoListItem>> ListAsync(CtoQuery query, int? userId, CancellationToken ct = default);
    Task<CtoApplication?> GetAsync(int id, int viewerId, bool isHrOrAdmin, CancellationToken ct = default);
    Task<ServiceResult> DecideAsync(int id, int reviewerId, CtoDecisionForm decision, CancellationToken ct = default);
    Task<ServiceResult> AddCreditAsync(CtoCreditForm form, int recordedById, CancellationToken ct = default);
    Task<int?> LatestIdAsync(int userId, CancellationToken ct = default);
}

/// <summary>
/// HRDS-PAD Form No. 08. Credits are earned when HR records overtime rendered and spent when a
/// request is approved; both go through CtoCreditLedger, which is append-only.
/// </summary>
public sealed class CtoService(ErmsDbContext db, IAppClock clock) : ICtoService
{
    public const int PageSize = 20;

    // ------------------------------------------------------------------ credits

    public async Task<CtoBalance> GetBalanceAsync(int userId, CancellationToken ct = default)
    {
        var lines = await db.CtoCreditLedger.AsNoTracking()
            .Where(l => l.UserId == userId)
            .Select(l => l.Hours)
            .ToListAsync(ct);

        var earned = lines.Where(h => h > 0m).Sum();
        var used = -lines.Where(h => h < 0m).Sum();

        // Requests waiting on HR are not in the ledger yet, but their hours are already spoken for.
        var pending = (await db.CtoApplications.AsNoTracking()
            .Where(c => c.UserId == userId && c.Status == LeaveStatuses.Pending)
            .Select(c => c.HoursUsed)
            .ToListAsync(ct)).Sum();

        return new CtoBalance(earned, used, pending);
    }

    public async Task<IReadOnlyList<CtoLedgerItem>> LedgerAsync(int userId, CancellationToken ct = default) =>
        await db.CtoCreditLedger.AsNoTracking()
            .Where(l => l.UserId == userId)
            .OrderByDescending(l => l.OvertimeDate).ThenByDescending(l => l.Id)
            .Select(l => new CtoLedgerItem(
                l.Id,
                l.Source,
                l.OvertimeDate,
                l.Hours,
                l.BalanceAfter,
                l.Remarks,
                l.CreatedById == null
                    ? null
                    : db.Users.Where(u => u.Id == l.CreatedById).Select(u => u.LastName + ", " + u.FirstName).FirstOrDefault(),
                l.CreatedAt))
            .Take(200)
            .ToListAsync(ct);

    /// <summary>HR records overtime rendered. This is the only way credits come in.</summary>
    public async Task<ServiceResult> AddCreditAsync(CtoCreditForm form, int recordedById, CancellationToken ct = default)
    {
        if (form.UserId is not int userId || !await db.Users.AnyAsync(u => u.Id == userId, ct))
        {
            return ServiceResult.Fail("Employee not found.", "Form.UserId");
        }

        if (NameText.Clean(form.OvertimeDate) is not { } dateText
            || !DateOnly.TryParse(dateText, System.Globalization.CultureInfo.InvariantCulture, out var date))
        {
            return ServiceResult.Fail("Enter the date the overtime was rendered.", "Form.OvertimeDate");
        }

        if (date > clock.Today)
        {
            return ServiceResult.Fail("Overtime cannot be recorded for a future date.", "Form.OvertimeDate");
        }

        if (NameText.Clean(form.Hours) is not { } hoursText
            || !decimal.TryParse(hoursText, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var hours))
        {
            return ServiceResult.Fail("Enter the number of hours earned.", "Form.Hours");
        }

        hours = decimal.Round(hours, 2);
        if (hours <= 0m || hours > 24m)
        {
            return ServiceResult.Fail("Hours earned must be between 0 and 24.", "Form.Hours");
        }

        var balance = await GetBalanceAsync(userId, ct);
        db.CtoCreditLedger.Add(new CtoCreditLedger
        {
            UserId = userId,
            Source = CtoSources.Earned,
            OvertimeDate = date,
            Hours = hours,
            BalanceAfter = balance.Remaining + hours,
            Remarks = NameText.Clean(form.Remarks),
            CreatedById = recordedById,
        });

        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok($"{hours:0.##} hours recorded.");
    }

    // ------------------------------------------------------------------ applying

    public async Task<ServiceResult<int>> ApplyAsync(int userId, CtoForm form, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking().Include(u => u.Position).FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return ServiceResult<int>.Fail("Employee not found.");
        }

        var errors = new List<FieldError>();

        var from = Date(form.DateFrom, "Form.DateFrom", "Enter the first day off.", errors);
        var to = Date(form.DateTo, "Form.DateTo", "Enter the last day off.", errors);

        if (from is { } f && to is { } t)
        {
            if (t < f)
            {
                errors.Add(new FieldError("Form.DateTo", "The last day cannot be before the first."));
            }
            else if (t.DayNumber - f.DayNumber + 1 > CtoRules.MaxConsecutiveDays)
            {
                // Rule 2 printed on the form itself.
                errors.Add(new FieldError("Form.DateTo",
                    $"CTO may run for at most {CtoRules.MaxConsecutiveDays} consecutive days in one availment."));
            }
        }

        decimal hours = 0m;
        if (NameText.Clean(form.HoursUsed) is not { } hoursText)
        {
            errors.Add(new FieldError("Form.HoursUsed", "Enter the number of hours."));
        }
        else if (!decimal.TryParse(hoursText, System.Globalization.NumberStyles.Number,
                     System.Globalization.CultureInfo.InvariantCulture, out hours))
        {
            errors.Add(new FieldError("Form.HoursUsed", "Enter a number of hours, like 4 or 8."));
        }
        else
        {
            hours = decimal.Round(hours, 2);
            if (hours <= 0m)
            {
                errors.Add(new FieldError("Form.HoursUsed", "Enter the number of hours."));
            }
            else if (hours % CtoRules.BlockHours != 0m)
            {
                // Rule 1 printed on the form itself.
                errors.Add(new FieldError("Form.HoursUsed",
                    $"CTO is taken in blocks of {CtoRules.BlockHours:0} or {CtoRules.BlockHours * 2:0} hours."));
            }
            else if (from is { } df && to is { } dt && dt >= df
                     && hours > (dt.DayNumber - df.DayNumber + 1) * CtoRules.HoursPerDay)
            {
                errors.Add(new FieldError("Form.HoursUsed", "More hours than there are working hours between the dates."));
            }
        }

        var purpose = NameText.Clean(form.Purpose);
        if (purpose is null)
        {
            errors.Add(new FieldError("Form.Purpose", "Say what the time off is for."));
        }

        if (from is { } of2 && to is { } ot2 && ot2 >= of2)
        {
            var clash = await db.CtoApplications.AsNoTracking()
                .AnyAsync(c => c.UserId == userId && c.Status != LeaveStatuses.Disapproved
                               && c.DateFrom <= ot2 && c.DateTo >= of2, ct);
            if (clash)
            {
                errors.Add(new FieldError("Form.DateFrom", "You already have a CTO request covering those days."));
            }

            var leaveClash = await db.LeaveApplications.AsNoTracking()
                .AnyAsync(l => l.UserId == userId && l.Status != LeaveStatuses.Disapproved
                               && l.DateFrom <= ot2 && l.DateTo >= of2, ct);
            if (leaveClash)
            {
                errors.Add(new FieldError("Form.DateFrom", "You already have a leave request covering those days."));
            }
        }

        var balance = await GetBalanceAsync(userId, ct);
        if (errors.Count == 0 && hours > balance.Available)
        {
            errors.Add(new FieldError("Form.HoursUsed",
                $"Only {balance.Available:0.##} hours are available" +
                (balance.Pending > 0m ? $" ({balance.Pending:0.##} are held by a request awaiting approval)" : "") + "."));
        }

        if (errors.Count > 0)
        {
            return ServiceResult<int>.Fail(errors);
        }

        var latest = await db.ServiceRecords.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.DateFrom).ThenByDescending(s => s.Id)
            .Select(s => new { s.StationPlace, s.Designation })
            .FirstOrDefaultAsync(ct);

        var application = new CtoApplication
        {
            UserId = userId,
            OfficeDepartment = NameText.Clean(latest?.StationPlace),
            Position = NameText.Clean(user.Position?.PositionName) ?? NameText.Clean(latest?.Designation),
            DateOfFiling = clock.Today,
            DateFrom = from!.Value,
            DateTo = to!.Value,
            InclusiveDates = NameText.Clean(form.InclusiveDates) ?? LeaveService.InclusiveText(from.Value, to.Value),
            HoursUsed = hours,
            DaysApplied = decimal.Round(hours / CtoRules.HoursPerDay, 2),
            Purpose = purpose,
            BalanceBefore = balance.Remaining,
            BalanceAfter = balance.Remaining - hours,
            Status = LeaveStatuses.Pending,
        };

        db.CtoApplications.Add(application);
        await db.SaveChangesAsync(ct);
        return ServiceResult<int>.Ok(application.Id, "CTO application filed. HR will review it.");
    }

    // ------------------------------------------------------------------ lists

    public async Task<PagedResult<CtoListItem>> ListAsync(CtoQuery query, int? userId, CancellationToken ct = default)
    {
        var q = db.CtoApplications.AsNoTracking().AsQueryable();

        // An employee only ever sees their own; userId is null only on the HR lists.
        if (userId is int mine)
        {
            q = q.Where(c => c.UserId == mine);
        }

        if (NameText.Clean(query.Status) is { } status)
        {
            q = q.Where(c => c.Status == status);
        }

        if (NameText.Clean(query.Search) is { } search)
        {
            q = q.Where(c => c.User!.LastName.Contains(search)
                             || c.User!.FirstName.Contains(search)
                             || c.Purpose!.Contains(search));
        }

        var total = await q.CountAsync(ct);
        var page = PagedResult<CtoListItem>.ClampPage(query.Page);

        var items = await q
            .OrderByDescending(c => c.DateOfFiling).ThenByDescending(c => c.Id)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(c => new CtoListItem(
                c.Id,
                c.UserId,
                c.User!.LastName + ", " + c.User!.FirstName,
                c.DateFrom,
                c.DateTo,
                c.HoursUsed,
                c.DaysApplied,
                c.Purpose,
                c.Status,
                c.DateOfFiling,
                c.ReviewedAt,
                c.ReviewedById == null
                    ? null
                    : db.Users.Where(u => u.Id == c.ReviewedById).Select(u => u.LastName + ", " + u.FirstName).FirstOrDefault()))
            .ToListAsync(ct);

        return new PagedResult<CtoListItem>
        {
            Items = items,
            Page = page,
            PageSize = PageSize,
            TotalCount = total,
        };
    }

    public async Task<CtoApplication?> GetAsync(int id, int viewerId, bool isHrOrAdmin, CancellationToken ct = default)
    {
        var application = await db.CtoApplications.AsNoTracking()
            .Include(c => c.User)
            .FirstOrDefaultAsync(c => c.Id == id, ct);

        // An employee may only open their own application, whatever id they type.
        return application is null || (!isHrOrAdmin && application.UserId != viewerId) ? null : application;
    }

    public async Task<int?> LatestIdAsync(int userId, CancellationToken ct = default) =>
        await db.CtoApplications.AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderByDescending(c => c.DateOfFiling).ThenByDescending(c => c.Id)
            .Select(c => (int?)c.Id)
            .FirstOrDefaultAsync(ct);

    // ------------------------------------------------------------------ the decision

    public async Task<ServiceResult> DecideAsync(int id, int reviewerId, CtoDecisionForm decision, CancellationToken ct = default)
    {
        var application = await db.CtoApplications.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (application is null)
        {
            return ServiceResult.Fail("CTO application not found.");
        }

        if (application.Status != LeaveStatuses.Pending)
        {
            return ServiceResult.Fail($"This application was already {application.Status.ToLowerInvariant()}.");
        }

        var verdict = NameText.Clean(decision.Decision)?.ToUpperInvariant();
        if (verdict is not (LeaveStatuses.Approved or LeaveStatuses.Disapproved))
        {
            return ServiceResult.Fail("Choose approve or disapprove.", "Decision.Decision");
        }

        var remarks = NameText.Clean(decision.HrRemarks);
        if (verdict == LeaveStatuses.Disapproved && remarks is null)
        {
            return ServiceResult.Fail("Say why it is disapproved; the reason is printed on the form.", "Decision.HrRemarks");
        }

        // Everything that can be refused is settled before the application is touched, so a refused
        // decision leaves no half-applied change behind.
        if (verdict == LeaveStatuses.Approved)
        {
            // Re-checked at approval: credits may have been spent by another request since this one was filed.
            var balance = await GetBalanceAsync(application.UserId, ct);
            if (application.HoursUsed > balance.Remaining)
            {
                return ServiceResult.Fail(
                    $"Only {balance.Remaining:0.##} hours are left, but this request is for {application.HoursUsed:0.##}.",
                    "Decision.Decision");
            }

            application.BalanceBefore = balance.Remaining;
            application.BalanceAfter = balance.Remaining - application.HoursUsed;

            db.CtoCreditLedger.Add(new CtoCreditLedger
            {
                UserId = application.UserId,
                Source = CtoSources.Used,
                OvertimeDate = application.DateFrom,
                Hours = -application.HoursUsed,
                BalanceAfter = application.BalanceAfter,
                Remarks = application.Purpose,
                ReferenceType = nameof(CtoApplication),
                ReferenceId = application.Id,
                CreatedById = reviewerId,
            });
        }

        application.Status = verdict;
        application.HrRemarks = remarks;
        application.ReviewedById = reviewerId;
        application.ReviewedAt = clock.UtcNow;

        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok(verdict == LeaveStatuses.Approved ? "CTO approved." : "CTO disapproved.");
    }

    // ------------------------------------------------------------------ helpers

    private static DateOnly? Date(string? value, string field, string message, List<FieldError> errors)
    {
        if (NameText.Clean(value) is not { } text)
        {
            errors.Add(new FieldError(field, message));
            return null;
        }

        if (!DateOnly.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var date))
        {
            errors.Add(new FieldError(field, "Use a date like 2026-03-15."));
            return null;
        }

        return date;
    }
}

/// <summary>Bound from the "Cto" section of appsettings.json.</summary>
public sealed class CtoOptions
{
    public string TemplatePath { get; set; } = "Templates/Cto_Form.xlsx";
    public string OfficeDepartment { get; set; } = "Cagayan National High School";
}