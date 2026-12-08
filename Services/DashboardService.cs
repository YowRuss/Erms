using Erms.Data;
using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Services.MasterData;
using Microsoft.EntityFrameworkCore;

namespace Erms.Services;

public sealed record HrDashboardModel(
    int ActiveEmployees,
    int TeachingStaff,
    int NonTeachingStaff,
    int InactiveEmployees,
    int Unassigned,
    int Positions,
    int LearningAreas,
    IReadOnlyList<HolidayListItem> UpcomingHolidays);

public sealed record EmployeeDashboardModel(
    string FullName,
    string RoleLabel,
    string? PositionName,
    int? SalaryGrade,
    string? LearningArea,
    int StepIncrement,
    IReadOnlyList<HolidayListItem> UpcomingHolidays,
    string? PdsStatus = null);

public interface IDashboardService
{
    Task<HrDashboardModel> GetHrDashboardAsync(CancellationToken ct = default);
    Task<EmployeeDashboardModel?> GetEmployeeDashboardAsync(int userId, CancellationToken ct = default);
}

public sealed class DashboardService(ErmsDbContext db, IHolidayService holidays, IAppClock clock) : IDashboardService
{
    public async Task<HrDashboardModel> GetHrDashboardAsync(CancellationToken ct = default)
    {
        var employees = db.Users.AsNoTracking().Where(u => u.RoleId == RoleIds.Employee);
        var active = employees.Where(u => u.Status == UserStatuses.Active);

        return new HrDashboardModel(
            await active.CountAsync(ct),
            await active.CountAsync(u => u.EmployeeType == EmployeeTypes.Teaching, ct),
            await active.CountAsync(u => u.EmployeeType == EmployeeTypes.NonTeaching, ct),
            await employees.CountAsync(u => u.Status == UserStatuses.Inactive, ct),
            await active.CountAsync(u => u.PositionId == null, ct),
            await db.Positions.CountAsync(ct),
            await db.LearningAreas.CountAsync(ct),
            await holidays.UpcomingAsync(clock.Today, 5, ct));
    }

    public async Task<EmployeeDashboardModel?> GetEmployeeDashboardAsync(int userId, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                u.FirstName,
                u.MiddleName,
                u.LastName,
                u.Suffix,
                u.RoleId,
                u.EmployeeType,
                u.StepIncrement,
                PositionName = u.Position != null ? u.Position.PositionName : null,
                SalaryGrade = u.Position != null ? (int?)u.Position.SalaryGrade : null,
                LearningArea = u.LearningArea != null ? u.LearningArea.Name : null,
                PdsStatus = u.PdsPersonalInfo != null ? u.PdsPersonalInfo.Status : null,
            })
            .FirstOrDefaultAsync(ct);

        if (user is null)
        {
            return null;
        }

        return new EmployeeDashboardModel(
            Common.NameText.FullName(user.FirstName, user.MiddleName, user.LastName, user.Suffix),
            RoleLabels.For(user.RoleId, user.EmployeeType),
            user.PositionName,
            user.SalaryGrade,
            user.LearningArea,
            user.StepIncrement,
            await holidays.UpcomingAsync(clock.Today, 5, ct),
            user.PdsStatus);
    }
}