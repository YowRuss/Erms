using Erms.Data;
using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Microsoft.EntityFrameworkCore;

namespace Erms.Services.Leave;

public interface ILeaveService
{
    Task<LeaveSubject?> GetSubjectAsync(int userId, CancellationToken ct = default);
    Task<LeaveBalance> GetBalanceAsync(int userId, CancellationToken ct = default);
    Task<IReadOnlyList<string>> MissingAsync(int userId, CancellationToken ct = default);
    Task<int> WorkingDaysBetweenAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    Task<ServiceResult<int>> ApplyAsync(int userId, LeaveForm form, CancellationToken ct = default);
    Task<PagedResult<LeaveListItem>> ListAsync(LeaveQuery query, int? userId, CancellationToken ct = default);
    Task<LeaveApplication?> GetAsync(int id, int viewerId, bool isHrOrAdmin, CancellationToken ct = default);
    Task<ServiceResult> DecideAsync(int id, int reviewerId, LeaveDecisionForm decision, CancellationToken ct = default);
    Task<int?> LatestIdAsync(int userId, CancellationToken ct = default);
}

/// <summary>
/// CS Form No. 6. One application is one row of LeaveApplications; approving it debits the employee's
/// leave credits through the existing append-only LeaveCreditLogs ledger.
/// </summary>
public sealed class LeaveService(
    ErmsDbContext db,
    IAppClock clock,
    LeaveOptions options,
    Erms.Services.Salary.ISalaryService salary) : ILeaveService
{
    public const int PageSize = 20;

    /// <summary>A request may not run longer than a school year; anything longer is a typo.</summary>
    public const int MaxCalendarDays = 366;

    // ------------------------------------------------------------------ the employee

    public async Task<LeaveSubject?> GetSubjectAsync(int userId, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking()
            .Include(u => u.Position)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return null;
        }

        // The office and the salary are whatever the employee's own service record last recorded.
        var latest = await db.ServiceRecords.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.DateFrom).ThenByDescending(s => s.Id)
            .Select(s => new { s.StationPlace, s.Salary, s.Designation })
            .FirstOrDefaultAsync(ct);

        var pay = await salary.GetSalaryAsync(userId, clock.Today, ct);

        return new LeaveSubject(
            NameText.ToUpperNameOrEmpty(user.LastName),
            NameText.ToUpperNameOrEmpty(user.FirstName),
            NameText.Clean(user.MiddleName),
            NameText.Clean(user.Suffix),
            NameText.Clean(user.Position?.PositionName) ?? NameText.Clean(latest?.Designation),
            NameText.Clean(latest?.StationPlace) ?? options.OfficeDepartment,
            // The matrix is the source once one is loaded; the service record keeps older systems working.
            pay?.Amount ?? latest?.Salary ?? 0m,
            pay?.SalaryGrade,
            pay?.Step,
            pay?.MatrixName);
    }

    public async Task<LeaveBalance> GetBalanceAsync(int userId, CancellationToken ct = default)
    {
        var b = await db.LeaveCreditBalances.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, ct);
        return b is null ? LeaveBalance.Empty : new LeaveBalance(b.VlBalance, b.SlBalance, b.ServiceCredits, b.SeminarCredits);
    }

    public async Task<IReadOnlyList<string>> MissingAsync(int userId, CancellationToken ct = default)
    {
        var subject = await GetSubjectAsync(userId, ct);
        var missing = new List<string>();
        if (subject is null)
        {
            return missing;
        }

        if (string.IsNullOrWhiteSpace(subject.Position)) missing.Add("a position on your account");
        if (string.IsNullOrWhiteSpace(subject.OfficeDepartment)) missing.Add("an office or department");
        if (subject.Salary <= 0m) missing.Add("a salary - either a salary schedule and step, or a service record line");
        return missing;
    }

    /// <summary>Weekdays in the range, less any holiday or suspension HR has recorded.</summary>
    public async Task<int> WorkingDaysBetweenAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (to < from)
        {
            return 0;
        }

        var holidays = await db.Holidays.AsNoTracking()
            .Where(h => h.HolidayDate >= from && h.HolidayDate <= to)
            .Select(h => h.HolidayDate)
            .ToListAsync(ct);
        var skip = holidays.ToHashSet();

        var days = 0;
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !skip.Contains(d))
            {
                days++;
            }
        }

        return days;
    }

    // ------------------------------------------------------------------ applying

    public async Task<ServiceResult<int>> ApplyAsync(int userId, LeaveForm form, CancellationToken ct = default)
    {
        var subject = await GetSubjectAsync(userId, ct);
        if (subject is null)
        {
            return ServiceResult<int>.Fail("Employee not found.");
        }

        var errors = new List<FieldError>();

        // ---- 6.A type of leave
        var type = NameText.Clean(form.LeaveType);
        if (type is null)
        {
            errors.Add(new FieldError("Form.LeaveType", "Choose the type of leave."));
        }
        else if (!LeaveTypes.IsValid(type))
        {
            errors.Add(new FieldError("Form.LeaveType", "That is not one of the leave types on the form."));
            type = null;
        }

        var others = NameText.Clean(form.LeaveTypeOthers);
        if (type == LeaveTypes.Others && others is null)
        {
            errors.Add(new FieldError("Form.LeaveTypeOthers", "Say which leave you are applying for."));
        }
        else if (type != LeaveTypes.Others)
        {
            others = null;
        }

        // ---- 6.B details of leave
        var detail = NameText.Clean(form.LeaveDetails);
        var specific = NameText.Clean(form.LeaveDetailsSpecific);
        if (detail is not null)
        {
            if (!LeaveDetails.IsValid(detail))
            {
                errors.Add(new FieldError("Form.LeaveDetails", "That is not one of the options on the form."));
                detail = null;
            }
            else if (type is not null && !LeaveDetails.For(type).Any(d => d.Detail == detail))
            {
                errors.Add(new FieldError("Form.LeaveDetails", $"The form does not offer that under {type}."));
                detail = null;
            }
        }

        if (detail is not null && LeaveDetails.Printed.First(d => d.Detail == detail).TextCell is not null && specific is null)
        {
            errors.Add(new FieldError("Form.LeaveDetailsSpecific",
                detail is LeaveDetails.InHospital or LeaveDetails.OutPatient
                    ? "Specify the illness."
                    : "Specify where."));
        }

        if (type is LeaveTypes.Sick or LeaveTypes.Vacation or LeaveTypes.SpecialPrivilege or LeaveTypes.Study && detail is null)
        {
            errors.Add(new FieldError("Form.LeaveDetails", "Choose a detail for this leave type."));
        }

        if (type == LeaveTypes.WomenSpecial && specific is null)
        {
            errors.Add(new FieldError("Form.LeaveDetailsSpecific", "Specify the illness."));
        }

        // ---- 6.C dates and working days
        var from = Date(form.DateFrom, "Form.DateFrom", "Enter the first day of leave.", errors);
        var to = Date(form.DateTo, "Form.DateTo", "Enter the last day of leave.", errors);

        if (from is { } f && to is { } t)
        {
            if (t < f)
            {
                errors.Add(new FieldError("Form.DateTo", "The last day cannot be before the first."));
            }
            else if (t.DayNumber - f.DayNumber + 1 > MaxCalendarDays)
            {
                errors.Add(new FieldError("Form.DateTo", $"A single application cannot run past {MaxCalendarDays} days."));
            }
        }

        var workingDays = Days(form.WorkingDays, "Form.WorkingDays", errors);
        if (workingDays is { } w)
        {
            if (w <= 0m)
            {
                errors.Add(new FieldError("Form.WorkingDays", "Enter the number of working days applied for."));
            }
            else if (from is { } f2 && to is { } t2 && t2 >= f2 && w > t2.DayNumber - f2.DayNumber + 1)
            {
                errors.Add(new FieldError("Form.WorkingDays", "More working days than there are days between the dates."));
            }
        }
        else
        {
            errors.Add(new FieldError("Form.WorkingDays", "Enter the number of working days applied for."));
        }

        // ---- 6.D commutation
        var commutation = NameText.Clean(form.Commutation) ?? Commutations.NotRequested;
        if (!Commutations.IsValid(commutation))
        {
            errors.Add(new FieldError("Form.Commutation", "Choose whether commutation is requested."));
        }

        // ---- no two requests may cover the same day
        if (from is { } of && to is { } ot && ot >= of)
        {
            var clash = await db.LeaveApplications.AsNoTracking()
                .Where(l => l.UserId == userId
                            && l.Status != LeaveStatuses.Disapproved
                            && l.DateFrom <= ot && l.DateTo >= of)
                .Select(l => new { l.DateFrom, l.DateTo })
                .FirstOrDefaultAsync(ct);
            if (clash is not null)
            {
                errors.Add(new FieldError("Form.DateFrom",
                    $"You already have a request covering {clash.DateFrom:MMM d, yyyy} to {clash.DateTo:MMM d, yyyy}."));
            }

            var ctoClash = await db.CtoApplications.AsNoTracking()
                .AnyAsync(c => c.UserId == userId && c.Status != LeaveStatuses.Disapproved
                               && c.DateFrom <= ot && c.DateTo >= of, ct);
            if (ctoClash)
            {
                errors.Add(new FieldError("Form.DateFrom", "You already have a CTO request covering those days."));
            }
        }

        if (errors.Count > 0)
        {
            return ServiceResult<int>.Fail(errors);
        }

        // ---- how much of it is paid
        var balance = await GetBalanceAsync(userId, ct);
        var bucket = LeaveTypes.Bucket(type!);
        var days = workingDays!.Value;
        var withPay = bucket is null ? days : Math.Min(balance.For(bucket), days);
        var withoutPay = days - withPay;

        // Frozen here, on the first day of the leave: a step increment or a new tranche later must not
        // change what a signed form said. The service record is the fallback until a matrix is loaded.
        var snapshot = await salary.GetSalaryAsync(userId, from!.Value, ct);
        var spans = await salary.SpansIncrementAsync(userId, from!.Value, to!.Value, ct);

        var application = new LeaveApplication
        {
            UserId = userId,
            OfficeDepartment = subject.OfficeDepartment,
            Position = subject.Position,
            Salary = snapshot?.Amount ?? subject.Salary,
            SalaryGrade = snapshot?.SalaryGrade,
            SalaryStep = snapshot?.Step,
            SalaryAsOf = snapshot is null ? null : from!.Value,
            SalarySpansIncrement = spans,
            DateOfFiling = clock.Today,
            LeaveType = type!,
            LeaveTypeOthers = others,
            LeaveDetails = detail,
            LeaveDetailsSpecific = specific,
            DateFrom = from!.Value,
            DateTo = to!.Value,
            InclusiveDates = NameText.Clean(form.InclusiveDates) ?? InclusiveText(from.Value, to.Value),
            WorkingDays = days,
            Commutation = commutation,
            DaysWithPay = withPay,
            DaysWithoutPay = withoutPay,
            PayStatus = withoutPay > 0m ? (withPay > 0m ? "Partly with pay" : "Without pay") : "With pay",
            Status = LeaveStatuses.Pending,
        };

        db.LeaveApplications.Add(application);
        await db.SaveChangesAsync(ct);
        return ServiceResult<int>.Ok(application.Id, "Leave application filed. HR will review it.");
    }

    // ------------------------------------------------------------------ lists

    public async Task<PagedResult<LeaveListItem>> ListAsync(LeaveQuery query, int? userId, CancellationToken ct = default)
    {
        var q = db.LeaveApplications.AsNoTracking().AsQueryable();

        // An employee only ever sees their own; userId is null only on the HR lists.
        if (userId is int mine)
        {
            q = q.Where(l => l.UserId == mine);
        }

        if (NameText.Clean(query.Status) is { } status)
        {
            q = q.Where(l => l.Status == status);
        }

        if (NameText.Clean(query.LeaveType) is { } type)
        {
            q = q.Where(l => l.LeaveType == type);
        }

        if (NameText.Clean(query.Search) is { } search)
        {
            q = q.Where(l => l.User!.LastName.Contains(search)
                             || l.User!.FirstName.Contains(search)
                             || l.LeaveType.Contains(search)
                             || l.LeaveTypeOthers!.Contains(search));
        }

        var total = await q.CountAsync(ct);
        var page = PagedResult<LeaveListItem>.ClampPage(query.Page);

        var items = await q
            .OrderByDescending(l => l.DateOfFiling).ThenByDescending(l => l.Id)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(l => new LeaveListItem(
                l.Id,
                l.UserId,
                l.User!.LastName + ", " + l.User!.FirstName,
                l.LeaveType,
                l.LeaveTypeOthers,
                l.DateFrom,
                l.DateTo,
                l.WorkingDays,
                l.Status,
                l.DateOfFiling,
                l.ReviewedAt,
                l.ReviewedById == null ? null : db.Users.Where(u => u.Id == l.ReviewedById).Select(u => u.LastName + ", " + u.FirstName).FirstOrDefault()))
            .ToListAsync(ct);

        return new PagedResult<LeaveListItem>
        {
            Items = items,
            Page = page,
            PageSize = PageSize,
            TotalCount = total,
        };
    }

    public async Task<LeaveApplication?> GetAsync(int id, int viewerId, bool isHrOrAdmin, CancellationToken ct = default)
    {
        var application = await db.LeaveApplications.AsNoTracking()
            .Include(l => l.User)
            .FirstOrDefaultAsync(l => l.Id == id, ct);

        // An employee may only open their own application, whatever id they type.
        return application is null || (!isHrOrAdmin && application.UserId != viewerId) ? null : application;
    }

    public async Task<int?> LatestIdAsync(int userId, CancellationToken ct = default) =>
        await db.LeaveApplications.AsNoTracking()
            .Where(l => l.UserId == userId)
            .OrderByDescending(l => l.DateOfFiling).ThenByDescending(l => l.Id)
            .Select(l => (int?)l.Id)
            .FirstOrDefaultAsync(ct);

    // ------------------------------------------------------------------ the decision

    public async Task<ServiceResult> DecideAsync(int id, int reviewerId, LeaveDecisionForm decision, CancellationToken ct = default)
    {
        var application = await db.LeaveApplications.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (application is null)
        {
            return ServiceResult.Fail("Leave application not found.");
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
            var bucket = LeaveTypes.Bucket(application.LeaveType);
            if (bucket is null)
            {
                application.DaysWithPay = application.WorkingDays;
                application.DaysWithoutPay = 0m;
                application.PayStatus = "With pay";
            }
            else
            {
                var result = await DebitAsync(application, bucket, decision, reviewerId, ct);
                if (!result.Succeeded)
                {
                    return result;
                }
            }
        }

        application.Status = verdict;
        application.HrRemarks = remarks;
        application.ReviewedById = reviewerId;
        application.ReviewedAt = clock.UtcNow;

        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok(verdict == LeaveStatuses.Approved ? "Leave approved." : "Leave disapproved.");
    }

    /// <summary>Takes the paid days out of the balance and writes the matching ledger line.</summary>
    private async Task<ServiceResult> DebitAsync(
        LeaveApplication application, string bucket, LeaveDecisionForm decision, int reviewerId, CancellationToken ct)
    {
        var balance = await db.LeaveCreditBalances.FirstOrDefaultAsync(b => b.UserId == application.UserId, ct);
        if (balance is null)
        {
            balance = new LeaveCreditBalance { UserId = application.UserId };
            db.LeaveCreditBalances.Add(balance);
        }

        var available = bucket == LeaveBuckets.Vacation ? balance.VlBalance : balance.SlBalance;

        // HR may put part of it on leave without pay; the rest has to be covered by credits.
        var withoutPay = application.DaysWithoutPay;
        if (NameText.Clean(decision.DaysWithoutPay) is { } typed)
        {
            if (!decimal.TryParse(typed, out var parsed) || parsed < 0m || parsed > application.WorkingDays)
            {
                return ServiceResult.Fail(
                    $"Days without pay must be between 0 and {application.WorkingDays:0.##}.", "Decision.DaysWithoutPay");
            }

            withoutPay = decimal.Round(parsed, 2);
        }

        var withPay = application.WorkingDays - withoutPay;
        if (withPay > available)
        {
            return ServiceResult.Fail(
                $"Only {available:0.###} {(bucket == LeaveBuckets.Vacation ? "vacation" : "sick")} credits are left, " +
                $"so {withPay:0.##} days cannot all be with pay. Raise days without pay to at least " +
                $"{application.WorkingDays - available:0.##}.",
                "Decision.DaysWithoutPay");
        }

        if (bucket == LeaveBuckets.Vacation)
        {
            balance.VlBalance -= withPay;
        }
        else
        {
            balance.SlBalance -= withPay;
        }

        balance.LastUpdatedAt = clock.UtcNow;

        application.DaysWithPay = withPay;
        application.DaysWithoutPay = withoutPay;
        application.CreditsDeducted = withPay;
        application.PayStatus = withoutPay > 0m ? (withPay > 0m ? "Partly with pay" : "Without pay") : "With pay";

        if (withPay > 0m)
        {
            db.LeaveCreditLogs.Add(new LeaveCreditLog
            {
                UserId = application.UserId,
                Source = LeaveCreditSources.LeaveDeduction,
                LeaveBucket = bucket,
                Amount = -withPay,
                BalanceAfter = bucket == LeaveBuckets.Vacation ? balance.VlBalance : balance.SlBalance,
                ReferenceType = nameof(LeaveApplication),
                ReferenceId = application.Id,
                Remarks = $"{application.LeaveType}, {application.DateFrom:MMM d} to {application.DateTo:MMM d, yyyy}",
                CreatedById = reviewerId,
            });
        }

        return ServiceResult.Ok();
    }

    // ------------------------------------------------------------------ helpers

    public static string InclusiveText(DateOnly from, DateOnly to) => from == to
        ? from.ToString("MMMM d, yyyy")
        : from.Year == to.Year && from.Month == to.Month
            ? $"{from:MMMM d}-{to:d, yyyy}"
            : from.Year == to.Year
                ? $"{from:MMMM d} - {to:MMMM d, yyyy}"
                : $"{from:MMMM d, yyyy} - {to:MMMM d, yyyy}";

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

    private static decimal? Days(string? value, string field, List<FieldError> errors)
    {
        if (NameText.Clean(value) is not { } text)
        {
            return null;
        }

        if (!decimal.TryParse(text, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var days))
        {
            errors.Add(new FieldError(field, "Enter a number of days, like 3 or 0.5."));
            return null;
        }

        return decimal.Round(days, 2);
    }
}

/// <summary>Bound from the "Leave" section of appsettings.json.</summary>
public sealed class LeaveOptions
{
    public string TemplatePath { get; set; } = "Templates/Leave_Form6.xlsx";

    /// <summary>Printed in box 1 when the employee's service record names no station.</summary>
    public string OfficeDepartment { get; set; } = "Cagayan National High School";
}