using Erms.Data;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Microsoft.EntityFrameworkCore;

namespace Erms.Services.Staff;

/// <summary>Directory status filters (the tab buttons).</summary>
public static class StaffFilters
{
    public const string All = "all";
    public const string Teaching = "teaching";
    public const string NonTeaching = "non-teaching";
    public const string Unassigned = "unassigned";
    public const string IncompletePds = "incomplete-pds";
    public const string Inactive = "inactive";

    public static string Normalize(string? value) =>
        value is Teaching or NonTeaching or Unassigned or IncompletePds or Inactive ? value : All;
}

public static class SexFilters
{
    public const string Male = "male";
    public const string Female = "female";
}

/// <summary>One directory row (projection: no password hash, no LONGBLOB photo bytes).</summary>
public sealed record StaffDirectoryItem(
    int Id,
    string Username,
    string FirstName,
    string? MiddleName,
    string LastName,
    string? Suffix,
    string? AgencyEmployeeNo,
    int EmployeeType,
    int? PositionId,
    string? PositionName,
    int? SalaryGrade,
    string? LearningArea,
    string? Email,
    string? Phone,
    string Status,
    DateOnly? SeparationDate,
    string? PdsStatus,
    bool HasPhoto)
{
    public string FullName => NameText.FullName(FirstName, MiddleName, LastName, Suffix);

    /// <summary>Directory format, surname first: "DELA CRUZ JR., JUAN S".</summary>
    public string DirectoryName =>
        $"{LastName}{(string.IsNullOrWhiteSpace(Suffix) ? "" : " " + Suffix)}, {FirstName}{(string.IsNullOrWhiteSpace(MiddleName) ? "" : " " + MiddleName.Trim()[0])}";

    public string Initials => $"{FirstName.FirstOrDefault()}{LastName.FirstOrDefault()}";
    public bool IsActive => Status == UserStatuses.Active;
    public string RoleLabel => PositionId is null ? "Unassigned" : RoleLabels.For(RoleIds.Employee, EmployeeType);
}

public sealed record StaffCounts(int All, int Teaching, int NonTeaching, int Unassigned, int IncompletePds, int Inactive);

/// <summary>Identity block shown at the top of every employee page.</summary>
public sealed record StaffIdentity(
    int Id,
    string Username,
    string FirstName,
    string? MiddleName,
    string LastName,
    string? Suffix,
    int EmployeeType,
    int? PositionId,
    string? PositionName,
    int? SalaryGrade,
    string Status,
    string? PdsStatus,
    string? AgencyEmployeeNo,
    bool HasPhoto)
{
    public string FullName => NameText.FullName(FirstName, MiddleName, LastName, Suffix);
    public string Initials => $"{FirstName.FirstOrDefault()}{LastName.FirstOrDefault()}";
    public bool IsActive => Status == UserStatuses.Active;
    public string RoleLabel => PositionId is null ? "Unassigned" : RoleLabels.For(RoleIds.Employee, EmployeeType);
}

public enum ChecklistState { Done, Optional, Missing }

/// <summary>One line of the PDS completeness checklist. Required parts must be Done for the PDS to be Complete.</summary>
public sealed record PdsChecklistItem(string Section, string Label, string Value, ChecklistState State, bool Required = false);

public sealed record StaffProfile(
    StaffIdentity Identity,
    string? Email,
    string? RecoveryEmail,
    string? LearningArea,
    int StepIncrement,
    DateOnly? LastIncrementDate,
    string? SeparationReason,
    DateOnly? SeparationDate,
    string? EmergencyContactPerson,
    string? EmergencyContactNumber,
    DateTime CreatedAt,
    PdsPersonalInfo? Pds,
    string? CitizenshipCountry,
    LeaveCreditBalance? Balance,
    IReadOnlyList<PdsChecklistItem> Checklist,
    int ServiceRecordCount,
    int SalnCount);

public sealed record SalnFilingRow(int Id, DateOnly AsOfDate, string? FilingType, string Status,
    decimal RealProperties, decimal PersonalProperties, decimal Liabilities, DateTime UpdatedAt, string ComplianceType)
{
    /// <summary>Net worth = (real + personal property, at acquisition cost) − liabilities.</summary>
    public decimal NetWorth => RealProperties + PersonalProperties - Liabilities;
}

public sealed record ServiceRecordRow(int Id, DateOnly DateFrom, DateOnly? DateTo, string Designation, string Status,
    decimal Salary, string? StationPlace, string? Branch, string? LeaveWithoutPay, DateOnly? SeparationDate, string? SeparationCause);

public interface IStaffDirectoryService
{
    Task<(PagedResult<StaffDirectoryItem> Page, StaffCounts Counts)> SearchAsync(StaffDirectoryQuery query, int pageSize, CancellationToken ct = default);
    Task<StaffIdentity?> GetIdentityAsync(int id, CancellationToken ct = default);
    Task<StaffProfile?> GetProfileAsync(int id, CancellationToken ct = default);

    /// <summary>
    /// The same profile for the signed-in user's own page, whatever their role. GetProfileAsync is
    /// the employee directory and deliberately sees only employees; HR and Admin have accounts too.
    /// </summary>
    Task<StaffProfile?> GetOwnProfileAsync(int id, CancellationToken ct = default);

    Task<IReadOnlyList<PdsChecklistItem>> GetPdsChecklistAsync(int id, CancellationToken ct = default);
    Task<PdsPersonalInfo?> GetPdsPersonalInfoAsync(int id, CancellationToken ct = default);
    Task<IReadOnlyList<SalnFilingRow>> GetSalnFilingsAsync(int id, CancellationToken ct = default);
    Task<IReadOnlyList<ServiceRecordRow>> GetServiceRecordAsync(int id, CancellationToken ct = default);
    Task<(byte[] Bytes, string ContentType)?> GetPhotoAsync(int id, CancellationToken ct = default);
}

public sealed class StaffDirectoryService(ErmsDbContext db, global::Erms.Services.Pds.IPdsService pdsService) : IStaffDirectoryService
{
    // Only these stored image types are ever served (a blob can never come back as HTML/script).
    private static readonly string[] SafeImageTypeList = ["image/jpeg", "image/png", "image/webp", "image/gif"];
    private static readonly HashSet<string> SafeImageTypes = new(SafeImageTypeList, StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ directory

    public async Task<(PagedResult<StaffDirectoryItem> Page, StaffCounts Counts)> SearchAsync(
        StaffDirectoryQuery query, int pageSize, CancellationToken ct = default)
    {
        // Search, sex and position narrow everything, so the tab counts always match what the tabs would show.
        var faceted = ApplyFacets(Employees(), query);

        var counts = new StaffCounts(
            await faceted.CountAsync(ct),
            await ApplyFilter(faceted, StaffFilters.Teaching).CountAsync(ct),
            await ApplyFilter(faceted, StaffFilters.NonTeaching).CountAsync(ct),
            await ApplyFilter(faceted, StaffFilters.Unassigned).CountAsync(ct),
            await ApplyFilter(faceted, StaffFilters.IncompletePds).CountAsync(ct),
            await ApplyFilter(faceted, StaffFilters.Inactive).CountAsync(ct));

        var filtered = ApplyFilter(faceted, StaffFilters.Normalize(query.Filter));
        var total = await filtered.CountAsync(ct);
        var page = Math.Min(PagedResult<StaffDirectoryItem>.ClampPage(query.Page), Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));

        var items = await filtered
            .OrderBy(u => u.LastName).ThenBy(u => u.FirstName).ThenBy(u => u.Username)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(u => new StaffDirectoryItem(
                u.Id, u.Username, u.FirstName, u.MiddleName, u.LastName, u.Suffix,
                u.PdsPersonalInfo != null ? u.PdsPersonalInfo.AgencyEmployeeNo : null,
                u.EmployeeType,
                u.PositionId,
                u.Position != null ? u.Position.PositionName : null,
                u.Position != null ? (int?)u.Position.SalaryGrade : null,
                u.LearningArea != null ? u.LearningArea.Name : null,
                u.Email,
                u.PdsPersonalInfo != null ? (u.PdsPersonalInfo.MobileNo ?? u.PdsPersonalInfo.TelephoneNo) : null,
                u.Status,
                u.SeparationDate,
                u.PdsPersonalInfo != null ? u.PdsPersonalInfo.Status : null,
                u.ProfileImage != null && u.ImageType != null && SafeImageTypeList.Contains(u.ImageType)))
            .ToListAsync(ct);

        return (new PagedResult<StaffDirectoryItem> { Items = items, Page = page, PageSize = pageSize, TotalCount = total }, counts);
    }

    private IQueryable<User> Employees() =>
        db.Users.AsNoTracking().Where(u => u.RoleId == RoleIds.Employee);

    private static IQueryable<User> ApplyFacets(IQueryable<User> q, StaffDirectoryQuery query)
    {
        var search = NameText.Clean(query.Search);
        if (search is not null)
        {
            // Every word must match a name part, the username/ID number, the Agency Employee No. or the e-mail.
            foreach (var term in search.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5))
            {
                q = q.Where(u => u.FirstName.Contains(term) || u.LastName.Contains(term)
                    || (u.MiddleName != null && u.MiddleName.Contains(term))
                    || u.Username.Contains(term)
                    || (u.Email != null && u.Email.Contains(term))
                    || (u.PdsPersonalInfo != null && u.PdsPersonalInfo.AgencyEmployeeNo != null
                        && u.PdsPersonalInfo.AgencyEmployeeNo.Contains(term)));
            }
        }

        q = query.Sex switch
        {
            SexFilters.Male => q.Where(u => u.PdsPersonalInfo != null && u.PdsPersonalInfo.Sex == Sexes.Male),
            SexFilters.Female => q.Where(u => u.PdsPersonalInfo != null && u.PdsPersonalInfo.Sex == Sexes.Female),
            _ => q,
        };

        if (query.PositionId is int positionId)
        {
            q = q.Where(u => u.PositionId == positionId);
        }

        return q;
    }

    /// <summary>
    /// Teaching / Non-Teaching / Unassigned split the ACTIVE employees (they add up to the active total);
    /// Incomplete PDS is active employees whose PDS is not Complete; Inactive is separated staff.
    /// </summary>
    private static IQueryable<User> ApplyFilter(IQueryable<User> q, string filter) => filter switch
    {
        StaffFilters.Teaching => q.Where(u => u.Status == UserStatuses.Active && u.PositionId != null && u.EmployeeType == EmployeeTypes.Teaching),
        StaffFilters.NonTeaching => q.Where(u => u.Status == UserStatuses.Active && u.PositionId != null && u.EmployeeType == EmployeeTypes.NonTeaching),
        StaffFilters.Unassigned => q.Where(u => u.Status == UserStatuses.Active && u.PositionId == null),
        StaffFilters.IncompletePds => q.Where(u => u.Status == UserStatuses.Active
            && (u.PdsPersonalInfo == null || u.PdsPersonalInfo.Status != PdsStatuses.Complete)),
        StaffFilters.Inactive => q.Where(u => u.Status == UserStatuses.Inactive),
        _ => q,
    };

    // ------------------------------------------------------------------ employee pages

    public Task<StaffIdentity?> GetIdentityAsync(int id, CancellationToken ct = default) =>
        IdentityOf(Employees(), id, ct);

    private Task<StaffIdentity?> IdentityOf(IQueryable<User> source, int id, CancellationToken ct) =>
        source
            .Where(u => u.Id == id)
            .Select(u => new StaffIdentity(
                u.Id, u.Username, u.FirstName, u.MiddleName, u.LastName, u.Suffix, u.EmployeeType, u.PositionId,
                u.Position != null ? u.Position.PositionName : null,
                u.Position != null ? (int?)u.Position.SalaryGrade : null,
                u.Status,
                u.PdsPersonalInfo != null ? u.PdsPersonalInfo.Status : null,
                u.PdsPersonalInfo != null ? u.PdsPersonalInfo.AgencyEmployeeNo : null,
                u.ProfileImage != null && u.ImageType != null && SafeImageTypeList.Contains(u.ImageType)))
            .FirstOrDefaultAsync(ct);

    public Task<StaffProfile?> GetProfileAsync(int id, CancellationToken ct = default) =>
        ProfileOf(Employees(), id, ct);

    public Task<StaffProfile?> GetOwnProfileAsync(int id, CancellationToken ct = default) =>
        ProfileOf(db.Users.AsNoTracking(), id, ct);

    private async Task<StaffProfile?> ProfileOf(IQueryable<User> source, int id, CancellationToken ct)
    {
        var identity = await IdentityOf(source, id, ct);
        if (identity is null)
        {
            return null;
        }

        var extra = await source
            .Where(u => u.Id == id)
            .Select(u => new
            {
                u.Email,
                u.RecoveryEmail,
                u.StepIncrement,
                u.LastIncrementDate,
                u.SeparationReason,
                u.SeparationDate,
                u.EmergencyContactPerson,
                u.EmergencyContactNumber,
                u.CreatedAt,
                LearningArea = u.LearningArea != null ? u.LearningArea.Name : null,
            })
            .FirstAsync(ct);

        var pds = await GetPdsPersonalInfoAsync(id, ct);
        var country = pds?.CountryId is int countryId
            ? await db.Countries.AsNoTracking().Where(c => c.Id == countryId).Select(c => c.Name).FirstOrDefaultAsync(ct)
            : null;

        return new StaffProfile(
            identity,
            extra.Email,
            extra.RecoveryEmail,
            extra.LearningArea,
            extra.StepIncrement,
            extra.LastIncrementDate,
            extra.SeparationReason,
            extra.SeparationDate,
            extra.EmergencyContactPerson,
            extra.EmergencyContactNumber,
            extra.CreatedAt,
            pds,
            country,
            await db.LeaveCreditBalances.AsNoTracking().FirstOrDefaultAsync(b => b.UserId == id, ct),
            await GetPdsChecklistAsync(id, ct),
            await db.ServiceRecords.CountAsync(s => s.UserId == id, ct),
            await db.SalnInfo.CountAsync(s => s.UserId == id, ct));
    }

    public Task<PdsPersonalInfo?> GetPdsPersonalInfoAsync(int id, CancellationToken ct = default) =>
        db.PdsPersonalInfo.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == id, ct);

    /// <summary>Same rules the PDS module uses to set Draft/Complete.</summary>
    public Task<IReadOnlyList<PdsChecklistItem>> GetPdsChecklistAsync(int id, CancellationToken ct = default) =>
        pdsService.GetChecklistAsync(id, ct);

    public async Task<IReadOnlyList<SalnFilingRow>> GetSalnFilingsAsync(int id, CancellationToken ct = default) =>
        await db.SalnInfo.AsNoTracking()
            .Where(s => s.UserId == id)
            .OrderByDescending(s => s.AsOfDate)
            .Select(s => new SalnFilingRow(
                s.Id, s.AsOfDate, s.FilingType, s.Status,
                s.RealProperties.Sum(r => (decimal?)r.AcquisitionCost) ?? 0m,
                s.PersonalProperties.Sum(p => (decimal?)p.AcquisitionCost) ?? 0m,
                s.Liabilities.Sum(l => (decimal?)l.OutstandingBalance) ?? 0m,
                s.UpdatedAt,
                s.ComplianceType))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<ServiceRecordRow>> GetServiceRecordAsync(int id, CancellationToken ct = default) =>
        await db.ServiceRecords.AsNoTracking()
            .Where(s => s.UserId == id)
            .OrderBy(s => s.DateFrom)
            .Select(s => new ServiceRecordRow(s.Id, s.DateFrom, s.DateTo, s.Designation, s.Status, s.Salary,
                s.StationPlace, s.Branch, s.LeaveWithoutPay, s.SeparationDate, s.SeparationCause))
            .ToListAsync(ct);

    public async Task<(byte[] Bytes, string ContentType)?> GetPhotoAsync(int id, CancellationToken ct = default)
    {
        var photo = await Employees()
            .Where(u => u.Id == id && u.ProfileImage != null)
            .Select(u => new { u.ProfileImage, u.ImageType })
            .FirstOrDefaultAsync(ct);

        if (photo?.ProfileImage is null || photo.ImageType is null || !SafeImageTypes.Contains(photo.ImageType))
        {
            return null;
        }

        return (photo.ProfileImage, photo.ImageType);
    }
}