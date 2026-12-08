using Erms.Data;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Microsoft.EntityFrameworkCore;

namespace Erms.Services.MasterData;

public sealed record HolidayListItem(int Id, DateOnly HolidayDate, string Name, string HolidayType);

public interface IHolidayService
{
    Task<IReadOnlyList<HolidayListItem>> ListAsync(int year, string? type, CancellationToken ct = default);
    Task<IReadOnlyList<HolidayListItem>> UpcomingAsync(DateOnly from, int take, CancellationToken ct = default);
    Task<ServiceResult<Holiday>> SaveAsync(HolidayInputModel input, CancellationToken ct = default);
    Task<ServiceResult> DeleteAsync(int id, CancellationToken ct = default);

    /// <summary>Adds the fixed and Easter-based regular holidays of a year (RA 9492) that are not yet listed.</summary>
    Task<ServiceResult> LoadRegularHolidaysAsync(int year, CancellationToken ct = default);

    /// <summary>All holiday dates in the range. Used for working-day calculations (leave filing).</summary>
    Task<HashSet<DateOnly>> GetHolidayDatesAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>Weekdays in [from, to] that are not holidays.</summary>
    Task<int> CountWorkingDaysAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    IReadOnlyList<CalendarMonth> BuildCalendar(int year, IReadOnlyList<HolidayListItem> holidays);
}

public sealed class HolidayService(ErmsDbContext db) : IHolidayService
{
    public async Task<IReadOnlyList<HolidayListItem>> ListAsync(int year, string? type, CancellationToken ct = default)
    {
        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31);
        var q = db.Holidays.AsNoTracking().Where(h => h.HolidayDate >= from && h.HolidayDate <= to);
        if (HolidayTypes.IsValid(type))
        {
            q = q.Where(h => h.HolidayType == type);
        }

        return await q.OrderBy(h => h.HolidayDate).ThenBy(h => h.Name)
            .Select(h => new HolidayListItem(h.Id, h.HolidayDate, h.Name, h.HolidayType))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<HolidayListItem>> UpcomingAsync(DateOnly from, int take, CancellationToken ct = default) =>
        await db.Holidays.AsNoTracking()
            .Where(h => h.HolidayDate >= from)
            .OrderBy(h => h.HolidayDate)
            .Take(take)
            .Select(h => new HolidayListItem(h.Id, h.HolidayDate, h.Name, h.HolidayType))
            .ToListAsync(ct);

    public async Task<ServiceResult<Holiday>> SaveAsync(HolidayInputModel input, CancellationToken ct = default)
    {
        var errors = new List<FieldError>();
        var name = NameText.Clean(input.Name) ?? string.Empty;

        if (input.HolidayDate is null)
        {
            errors.Add(new FieldError(nameof(input.HolidayDate), "Date is required."));
        }

        if (name.Length == 0)
        {
            errors.Add(new FieldError(nameof(input.Name), "Holiday name is required."));
        }

        if (!HolidayTypes.IsValid(input.HolidayType))
        {
            errors.Add(new FieldError(nameof(input.HolidayType), "Choose Regular Holiday, Special Non-Working or School Suspension."));
        }

        if (errors.Count > 0)
        {
            return ServiceResult<Holiday>.Fail(errors);
        }

        var date = input.HolidayDate!.Value;
        var id = input.Id ?? 0;

        if (await db.Holidays.AnyAsync(h => h.HolidayDate == date && h.Name == name && h.Id != id, ct))
        {
            return ServiceResult<Holiday>.Fail($"\"{name}\" is already listed on {date:MMM d, yyyy}.", nameof(input.Name));
        }

        Holiday? holiday;
        if (id == 0)
        {
            holiday = new Holiday();
            db.Holidays.Add(holiday);
        }
        else
        {
            holiday = await db.Holidays.FirstOrDefaultAsync(h => h.Id == id, ct);
            if (holiday is null)
            {
                return ServiceResult<Holiday>.Fail("Holiday not found. It may have been deleted.");
            }
        }

        holiday.HolidayDate = date;
        holiday.Name = name;
        holiday.HolidayType = input.HolidayType;
        await db.SaveChangesAsync(ct);

        return ServiceResult<Holiday>.Ok(holiday, id == 0 ? $"\"{name}\" added." : $"\"{name}\" updated.");
    }

    public async Task<ServiceResult> DeleteAsync(int id, CancellationToken ct = default)
    {
        var holiday = await db.Holidays.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (holiday is null)
        {
            return ServiceResult.Fail("Holiday not found. It may already have been deleted.");
        }

        db.Holidays.Remove(holiday);
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok($"\"{holiday.Name}\" ({holiday.HolidayDate:MMM d, yyyy}) deleted.");
    }

    public async Task<ServiceResult> LoadRegularHolidaysAsync(int year, CancellationToken ct = default)
    {
        if (year is < 2000 or > 2100)
        {
            return ServiceResult.Fail("Choose a year between 2000 and 2100.");
        }

        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31);
        var existing = await db.Holidays.AsNoTracking()
            .Where(h => h.HolidayDate >= from && h.HolidayDate <= to)
            .Select(h => new { h.HolidayDate, h.Name })
            .ToListAsync(ct);
        var existingKeys = existing.Select(h => (h.HolidayDate, h.Name.ToUpperInvariant())).ToHashSet();

        var added = 0;
        foreach (var (date, name) in PhilippineHolidays.Regular(year))
        {
            if (existingKeys.Contains((date, name.ToUpperInvariant())))
            {
                continue;
            }

            db.Holidays.Add(new Holiday { HolidayDate = date, Name = name, HolidayType = HolidayTypes.Regular });
            added++;
        }

        if (added > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return ServiceResult.Ok(added > 0
            ? $"Added {added} regular holiday(s) for {year}. Add Eid'l Fitr, Eid'l Adha and special days once proclaimed."
            : $"All standard regular holidays for {year} are already listed.");
    }

    public async Task<HashSet<DateOnly>> GetHolidayDatesAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var dates = await db.Holidays.AsNoTracking()
            .Where(h => h.HolidayDate >= from && h.HolidayDate <= to)
            .Select(h => h.HolidayDate)
            .ToListAsync(ct);
        return [.. dates];
    }

    public async Task<int> CountWorkingDaysAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (to < from)
        {
            return 0;
        }

        var holidays = await GetHolidayDatesAsync(from, to, ct);
        return WorkingDays.Count(from, to, holidays);
    }

    public IReadOnlyList<CalendarMonth> BuildCalendar(int year, IReadOnlyList<HolidayListItem> holidays)
    {
        var byDate = holidays.GroupBy(h => h.HolidayDate).ToDictionary(g => g.Key, g => (IReadOnlyList<HolidayListItem>)g.ToList());
        var months = new List<CalendarMonth>(12);

        for (var month = 1; month <= 12; month++)
        {
            var first = new DateOnly(year, month, 1);
            var days = DateTime.DaysInMonth(year, month);
            var weeks = new List<IReadOnlyList<CalendarDay?>>();
            var week = new CalendarDay?[7];
            var column = (int)first.DayOfWeek; // Sunday-first grid

            for (var d = 1; d <= days; d++)
            {
                var date = new DateOnly(year, month, d);
                week[column] = new CalendarDay(date, byDate.TryGetValue(date, out var list) ? list : []);
                column++;
                if (column == 7)
                {
                    weeks.Add(week);
                    week = new CalendarDay?[7];
                    column = 0;
                }
            }

            if (column > 0)
            {
                weeks.Add(week);
            }

            months.Add(new CalendarMonth(year, month, weeks));
        }

        return months;
    }
}

public static class WorkingDays
{
    /// <summary>Counts Monday-Friday dates in [from, to] that are not in <paramref name="holidays"/>.</summary>
    public static int Count(DateOnly from, DateOnly to, IReadOnlySet<DateOnly> holidays)
    {
        var count = 0;
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !holidays.Contains(d))
            {
                count++;
            }
        }

        return count;
    }
}

/// <summary>
/// Regular holidays fixed by law (RA 9492 as amended) or computable from Easter. Eid'l Fitr and
/// Eid'l Adha are regular holidays too but are set yearly by proclamation, as are special days.
/// </summary>
public static class PhilippineHolidays
{
    public static IEnumerable<(DateOnly Date, string Name)> Regular(int year)
    {
        var easter = EasterSunday(year);
        yield return (new DateOnly(year, 1, 1), "New Year's Day");
        yield return (easter.AddDays(-3), "Maundy Thursday");
        yield return (easter.AddDays(-2), "Good Friday");
        yield return (new DateOnly(year, 4, 9), "Araw ng Kagitingan");
        yield return (new DateOnly(year, 5, 1), "Labor Day");
        yield return (new DateOnly(year, 6, 12), "Independence Day");
        yield return (LastMondayOfAugust(year), "National Heroes Day");
        yield return (new DateOnly(year, 11, 30), "Bonifacio Day");
        yield return (new DateOnly(year, 12, 25), "Christmas Day");
        yield return (new DateOnly(year, 12, 30), "Rizal Day");
    }

    /// <summary>Gregorian Easter (Anonymous / Meeus-Jones-Butcher algorithm).</summary>
    public static DateOnly EasterSunday(int year)
    {
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = ((19 * a) + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + (2 * e) + (2 * i) - h - k) % 7;
        var m = (a + (11 * h) + (22 * l)) / 451;
        var month = (h + l - (7 * m) + 114) / 31;
        var day = ((h + l - (7 * m) + 114) % 31) + 1;
        return new DateOnly(year, month, day);
    }

    private static DateOnly LastMondayOfAugust(int year)
    {
        var date = new DateOnly(year, 8, 31);
        while (date.DayOfWeek != DayOfWeek.Monday)
        {
            date = date.AddDays(-1);
        }

        return date;
    }
}
