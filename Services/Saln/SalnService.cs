using System.Globalization;
using Erms.Data;
using Erms.Infrastructure;
using Erms.Models.Constants;
using Erms.Models.Entities;
using Erms.Models.ViewModels;
using Erms.Services.Common;
using Erms.Services.Staff;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Erms.Services.Saln;

/// <summary>Settings section "Saln".</summary>
public sealed class SalnOptions
{
    public const string Section = "Saln";

    /// <summary>The 2025 SALN Form (Word), relative to the project folder or a full path.</summary>
    public string TemplatePath { get; set; } = "Templates/SALN_2025.docx";

    /// <summary>Pre-filled "Agency/Office" for new SALNs (blank = App:OrganizationName).</summary>
    public string? DefaultAgency { get; set; }

    /// <summary>Pre-filled "Office address" for new SALNs.</summary>
    public string? DefaultOfficeAddress { get; set; }
}

public interface ISalnService
{
    Task<IReadOnlyList<SalnFilingRow>> ListAsync(int userId, CancellationToken ct = default);

    /// <summary>A SALN with all its rows; <paramref name="ownerId"/> limits it to that user (null = any, for HR).</summary>
    Task<SalnInfo?> GetAsync(int salnId, int? ownerId, CancellationToken ct = default);

    Task<SalnDeclarant?> GetDeclarantAsync(int userId, CancellationToken ct = default);

    /// <summary>
    /// Starts a SALN for the given compliance and date, pre-filled from the employee's previous SALN
    /// (assets, liabilities, interests, relatives, spouse) or else from the PDS (spouse, children, ID).
    /// </summary>
    Task<ServiceResult<int>> CreateAsync(int userId, SalnForm start, bool copyPrevious, CancellationToken ct = default);

    Task<ServiceResult> SaveAsync(int userId, int salnId, SalnForm form, CancellationToken ct = default);
    Task<ServiceResult> SubmitAsync(int userId, int salnId, CancellationToken ct = default);
    Task<ServiceResult> DeleteAsync(int userId, int salnId, CancellationToken ct = default);

    /// <summary>HR: send a submitted SALN back to the employee as a draft.</summary>
    Task<ServiceResult> ReturnAsync(int employeeId, int salnId, CancellationToken ct = default);

    SalnForm ToForm(SalnInfo saln);

    /// <summary>What must still be filled in before submitting.</summary>
    IReadOnlyList<string> Missing(SalnInfo saln);
}

public sealed class SalnService(
    ErmsDbContext db,
    IAppClock clock,
    IOptions<SalnOptions> options,
    IConfiguration configuration) : ISalnService
{
    public const int MaxRows = 50;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ------------------------------------------------------------------ reading

    public async Task<IReadOnlyList<SalnFilingRow>> ListAsync(int userId, CancellationToken ct = default) =>
        await db.SalnInfo.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.AsOfDate)
            .Select(s => new SalnFilingRow(
                s.Id, s.AsOfDate, s.FilingType, s.Status,
                s.RealProperties.Sum(r => (decimal?)r.AcquisitionCost) ?? 0m,
                s.PersonalProperties.Sum(p => (decimal?)p.AcquisitionCost) ?? 0m,
                s.Liabilities.Sum(l => (decimal?)l.OutstandingBalance) ?? 0m,
                s.UpdatedAt,
                s.ComplianceType))
            .ToListAsync(ct);

    public async Task<SalnInfo?> GetAsync(int salnId, int? ownerId, CancellationToken ct = default)
    {
        var saln = await Query(tracking: false).FirstOrDefaultAsync(s => s.Id == salnId && (ownerId == null || s.UserId == ownerId), ct);
        if (saln is not null) Order(saln);
        return saln;
    }

    public async Task<SalnDeclarant?> GetDeclarantAsync(int userId, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        return user is null ? null : new SalnDeclarant(user.LastName, user.FirstName, Initial(user.MiddleName), NameText.Clean(user.Suffix));
    }

    private IQueryable<SalnInfo> Query(bool tracking)
    {
        var q = db.SalnInfo
            .Include(s => s.UnmarriedChildren)
            .Include(s => s.RealProperties)
            .Include(s => s.PersonalProperties)
            .Include(s => s.Liabilities)
            .Include(s => s.BusinessInterests)
            .Include(s => s.RelativesGov)
            .AsSplitQuery();
        return tracking ? q : q.AsNoTracking();
    }

    private static void Order(SalnInfo s)
    {
        s.UnmarriedChildren = [.. s.UnmarriedChildren.OrderBy(x => x.Id)];
        s.RealProperties = [.. s.RealProperties.OrderBy(x => x.Id)];
        s.PersonalProperties = [.. s.PersonalProperties.OrderBy(x => x.Id)];
        s.Liabilities = [.. s.Liabilities.OrderBy(x => x.Id)];
        s.BusinessInterests = [.. s.BusinessInterests.OrderBy(x => x.Id)];
        s.RelativesGov = [.. s.RelativesGov.OrderBy(x => x.Id)];
    }

    // ------------------------------------------------------------------ create

    public async Task<ServiceResult<int>> CreateAsync(int userId, SalnForm start, bool copyPrevious, CancellationToken ct = default)
    {
        var errors = new List<FieldError>();
        var asOf = ParseAsOf(start, errors);
        if (errors.Count > 0 || asOf is null)
        {
            return ServiceResult<int>.Fail(errors);
        }

        var existing = await db.SalnInfo.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId && s.AsOfDate == asOf.Value, ct);
        if (existing is not null)
        {
            return ServiceResult<int>.Fail($"You already have a SALN as of {asOf.Value.ToString("MMMM d, yyyy", Inv)}. Open it from the list below.",
                start.ComplianceType == SalnCompliance.Annual ? nameof(SalnForm.AnnualYear) : nameof(SalnForm.AsOfDate));
        }

        var user = await db.Users.AsNoTracking().Include(u => u.Position).FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return ServiceResult<int>.Fail("Account not found.");
        }

        var saln = new SalnInfo
        {
            UserId = userId,
            ComplianceType = start.ComplianceType!,
            AsOfDate = asOf.Value,
            Status = SalnStatuses.Draft,
            DeclarantPosition = user.Position?.PositionName,
            DeclarantAgency = NameText.Clean(options.Value.DefaultAgency) ?? NameText.Clean(configuration["App:OrganizationName"]),
            DeclarantAddress = NameText.Clean(options.Value.DefaultOfficeAddress),
            DateAccomplished = clock.Today,
        };

        var previous = copyPrevious
            ? await Query(tracking: false).Where(s => s.UserId == userId).OrderByDescending(s => s.AsOfDate).FirstOrDefaultAsync(ct)
            : null;

        if (previous is not null)
        {
            Order(previous);
            saln.DeclarantPosition = previous.DeclarantPosition ?? saln.DeclarantPosition;
            saln.DeclarantAgency = previous.DeclarantAgency ?? saln.DeclarantAgency;
            saln.DeclarantAddress = previous.DeclarantAddress ?? saln.DeclarantAddress;
            saln.SpouseFamilyName = previous.SpouseFamilyName;
            saln.SpouseFirstName = previous.SpouseFirstName;
            saln.SpouseMiddleInitial = previous.SpouseMiddleInitial;
            saln.SpousePosition = previous.SpousePosition;
            saln.SpouseAgency = previous.SpouseAgency;
            saln.SpouseOfficeAddress = previous.SpouseOfficeAddress;
            saln.FilingType = previous.FilingType;
            saln.OtherSpouses = previous.OtherSpouses;
            saln.HasBusinessInterests = previous.HasBusinessInterests;
            saln.HasRelativesGov = previous.HasRelativesGov;
            saln.DeclarantIdType = previous.DeclarantIdType;
            saln.DeclarantIdNo = previous.DeclarantIdNo;
            saln.DeclarantIdDateIssued = previous.DeclarantIdDateIssued;
            saln.SpouseIdType = previous.SpouseIdType;
            saln.SpouseIdNo = previous.SpouseIdNo;
            saln.SpouseIdDateIssued = previous.SpouseIdDateIssued;

            saln.RealProperties = [.. previous.RealProperties.Select(r => new SalnRealProperty
            {
                Description = r.Description, Kind = r.Kind, ExactLocation = r.ExactLocation, AssessedValue = r.AssessedValue,
                CurrentFairMarketValue = r.CurrentFairMarketValue, AcquisitionYear = r.AcquisitionYear, AcquisitionMode = r.AcquisitionMode,
                AcquisitionCost = r.AcquisitionCost,
            })];
            saln.PersonalProperties = [.. previous.PersonalProperties.Select(p => new SalnPersonalProperty
            {
                Description = p.Description, YearAcquired = p.YearAcquired, AcquisitionCost = p.AcquisitionCost,
            })];
            saln.Liabilities = [.. previous.Liabilities.Select(l => new SalnLiability
            {
                Nature = l.Nature, NameOfCreditor = l.NameOfCreditor, OutstandingBalance = l.OutstandingBalance,
            })];
            saln.BusinessInterests = [.. previous.BusinessInterests.Select(b => new SalnBusinessInterest
            {
                NameOfEntity = b.NameOfEntity, BusinessAddress = b.BusinessAddress, NatureOfBusinessInterest = b.NatureOfBusinessInterest,
                DateOfAcquisition = b.DateOfAcquisition,
            })];
            saln.RelativesGov = [.. previous.RelativesGov.Select(r => new SalnRelativeGov
            {
                NameOfRelative = r.NameOfRelative, Relationship = r.Relationship, Position = r.Position,
                NameOfAgencyOfficeAddress = r.NameOfAgencyOfficeAddress,
            })];
        }
        else
        {
            // First SALN: spouse and ID from the PDS.
            var spouse = await db.PdsSpouses.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId, ct);
            if (spouse is not null && NameText.Clean(spouse.Surname) is not null)
            {
                saln.SpouseFamilyName = NameText.Clean(spouse.Surname);
                saln.SpouseFirstName = NameText.Clean(spouse.FirstName);
                saln.SpouseMiddleInitial = Initial(spouse.MiddleName);
                saln.SpousePosition = Truncate(NameText.Clean(spouse.Occupation), 150);
                saln.SpouseAgency = Truncate(NameText.Clean(spouse.EmployerBusinessName), 255);
                saln.SpouseOfficeAddress = Truncate(NameText.Clean(spouse.BusinessAddress), 500);
            }
            else
            {
                saln.FilingType = SalnFilingTypes.NotApplicable;
            }

            var page4 = await db.PdsPage4Details.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);
            saln.DeclarantIdType = Truncate(NameText.Clean(page4?.GovIssuedId), 100);
            saln.DeclarantIdNo = Truncate(NameText.Clean(page4?.IdLicensePassportNo), 100);
            saln.DeclarantIdDateIssued = Truncate(NameText.Clean(page4?.DatePlaceOfIssuance), 100);
        }

        // Unmarried children below 18 as of the SALN date: the PDS list (ages recomputed), else the previous SALN.
        var pdsChildren = await db.PdsChildren.AsNoTracking().Where(c => c.UserId == userId && c.DateOfBirth != null).OrderBy(c => c.Id).ToListAsync(ct);
        IEnumerable<(string Name, DateOnly Born)> children = pdsChildren.Count > 0
            ? pdsChildren.Select(c => (c.ChildName, c.DateOfBirth!.Value))
            : previous?.UnmarriedChildren.Select(c => (c.Name, c.DateOfBirth)) ?? [];
        saln.UnmarriedChildren = [.. children
            .Select(c => (c.Name, c.Born, Age: AgeOn(c.Born, asOf.Value)))
            .Where(c => c.Age is >= 0 and < 18)
            .Select(c => new SalnUnmarriedChild { Name = Truncate(NameText.ToUpperName(c.Name), 150) ?? c.Name, DateOfBirth = c.Born, Age = c.Age })];

        db.SalnInfo.Add(saln);
        await db.SaveChangesAsync(ct);
        return ServiceResult<int>.Ok(saln.Id, previous is null
            ? "SALN started. Your spouse, children and ID were copied from your PDS; add your assets and liabilities."
            : $"SALN started from your SALN as of {previous.AsOfDate.ToString("MMMM d, yyyy", Inv)}. Update the values that changed.");
    }

    // ------------------------------------------------------------------ save

    public async Task<ServiceResult> SaveAsync(int userId, int salnId, SalnForm form, CancellationToken ct = default)
    {
        var saln = await Query(tracking: true).FirstOrDefaultAsync(s => s.Id == salnId && s.UserId == userId, ct);
        if (saln is null)
        {
            return ServiceResult.Fail("SALN not found.");
        }

        if (saln.Status != SalnStatuses.Draft)
        {
            return ServiceResult.Fail("This SALN was submitted. Ask HR to return it to you if something needs to change.");
        }

        var errors = new List<FieldError>();
        var asOf = ParseAsOf(form, errors);
        var effective = asOf ?? saln.AsOfDate;

        string? Text(string? value, int max, string field)
        {
            var clean = NameText.Clean(value);
            if (clean is not null && clean.Length > max)
            {
                errors.Add(new FieldError(field, $"Use at most {max} characters."));
            }

            return clean;
        }

        var position = Text(form.DeclarantPosition, 150, nameof(form.DeclarantPosition));
        var agency = Text(form.DeclarantAgency, 255, nameof(form.DeclarantAgency));
        var address = Text(form.DeclarantAddress, 500, nameof(form.DeclarantAddress));
        var spouseFamily = Upper(Text(form.SpouseFamilyName, 100, nameof(form.SpouseFamilyName)));
        var spouseFirst = Upper(Text(form.SpouseFirstName, 100, nameof(form.SpouseFirstName)));
        var spouseMi = Upper(Text(form.SpouseMiddleInitial, 10, nameof(form.SpouseMiddleInitial)));
        var spousePosition = Text(form.SpousePosition, 150, nameof(form.SpousePosition));
        var spouseAgency = Text(form.SpouseAgency, 255, nameof(form.SpouseAgency));
        var spouseAddress = Text(form.SpouseOfficeAddress, 500, nameof(form.SpouseOfficeAddress));
        var filingType = NameText.Clean(form.FilingType);
        if (filingType is not null && !SalnFilingTypes.IsValid(filingType))
        {
            errors.Add(new FieldError(nameof(form.FilingType), "Choose joint filing, separate filing or not applicable."));
        }

        string? otherSpouses = null;
        if (!form.OtherSpousesNotApplicable)
        {
            var lines = (form.OtherSpouses ?? "").Split('\n').Select(l => NameText.Clean(l)).OfType<string>().ToList();
            otherSpouses = lines.Count == 0 ? null : string.Join("\n", lines.Select(l => l.ToUpperInvariant()));
            if (otherSpouses is { Length: > 500 }) errors.Add(new FieldError(nameof(form.OtherSpouses), "Use at most 500 characters."));
        }

        var dateAccomplished = ParseDate(form.DateAccomplished, nameof(form.DateAccomplished), errors);
        var idType = Text(form.DeclarantIdType, 100, nameof(form.DeclarantIdType));
        var idNo = Text(form.DeclarantIdNo, 100, nameof(form.DeclarantIdNo));
        var idIssued = Text(form.DeclarantIdDateIssued, 100, nameof(form.DeclarantIdDateIssued));
        var spouseIdType = Text(form.SpouseIdType, 100, nameof(form.SpouseIdType));
        var spouseIdNo = Text(form.SpouseIdNo, 100, nameof(form.SpouseIdNo));
        var spouseIdIssued = Text(form.SpouseIdDateIssued, 100, nameof(form.SpouseIdDateIssued));

        // ---- rows (blank rows are skipped; keys use the posted index)
        var children = new List<(int? Id, SalnUnmarriedChild Row)>();
        for (var i = 0; i < form.Children.Count; i++)
        {
            var r = form.Children[i];
            if (Blank(r.Name, r.DateOfBirth)) continue;
            var key = $"Children[{i}].";
            var name = Upper(Text(r.Name, 150, key + "Name"));
            if (name is null) errors.Add(new FieldError(key + "Name", "Enter the child's name."));
            var born = ParseDate(r.DateOfBirth, key + "DateOfBirth", errors);
            if (born is null && NameText.Clean(r.DateOfBirth) is null) errors.Add(new FieldError(key + "DateOfBirth", "Enter the date of birth."));
            var age = born is { } b ? AgeOn(b, effective) : 0;
            if (born is not null && (age < 0 || age >= 18))
            {
                errors.Add(new FieldError(key + "DateOfBirth", age < 0
                    ? "Born after the SALN date."
                    : $"Only children below 18 as of {effective.ToString("MMMM d, yyyy", Inv)} are listed."));
            }

            children.Add((r.Id, new SalnUnmarriedChild { Name = name ?? "", DateOfBirth = born ?? default, Age = Math.Clamp(age, 0, 17) }));
        }

        var real = new List<(int? Id, SalnRealProperty Row)>();
        for (var i = 0; i < form.Real.Count; i++)
        {
            var r = form.Real[i];
            if (Blank(r.Description, r.Kind, r.ExactLocation, r.AssessedValue, r.CurrentFairMarketValue, r.AcquisitionYear, r.AcquisitionMode, r.AcquisitionCost)) continue;
            var key = $"Real[{i}].";
            var description = Text(r.Description, 255, key + "Description");
            if (description is null) errors.Add(new FieldError(key + "Description", "Describe the property (e.g. lot, house and lot)."));
            real.Add((r.Id, new SalnRealProperty
            {
                Description = description ?? "",
                Kind = Text(r.Kind, 100, key + "Kind"),
                ExactLocation = Text(r.ExactLocation, 500, key + "ExactLocation"),
                AssessedValue = Money(r.AssessedValue, key + "AssessedValue", required: false, errors),
                CurrentFairMarketValue = Money(r.CurrentFairMarketValue, key + "CurrentFairMarketValue", required: false, errors),
                AcquisitionYear = Year(r.AcquisitionYear, key + "AcquisitionYear", effective, errors),
                AcquisitionMode = Text(r.AcquisitionMode, 100, key + "AcquisitionMode"),
                AcquisitionCost = Money(r.AcquisitionCost, key + "AcquisitionCost", required: true, errors) ?? 0,
            }));
        }

        var personal = new List<(int? Id, SalnPersonalProperty Row)>();
        for (var i = 0; i < form.Personal.Count; i++)
        {
            var r = form.Personal[i];
            if (Blank(r.Description, r.YearAcquired, r.AcquisitionCost)) continue;
            var key = $"Personal[{i}].";
            var description = Text(r.Description, 255, key + "Description");
            if (description is null) errors.Add(new FieldError(key + "Description", "Describe the property (e.g. car, jewelry, cash)."));
            personal.Add((r.Id, new SalnPersonalProperty
            {
                Description = description ?? "",
                YearAcquired = Year(r.YearAcquired, key + "YearAcquired", effective, errors),
                AcquisitionCost = Money(r.AcquisitionCost, key + "AcquisitionCost", required: true, errors) ?? 0,
            }));
        }

        var liabilities = new List<(int? Id, SalnLiability Row)>();
        for (var i = 0; i < form.Liabilities.Count; i++)
        {
            var r = form.Liabilities[i];
            if (Blank(r.Nature, r.NameOfCreditor, r.OutstandingBalance)) continue;
            var key = $"Liabilities[{i}].";
            var nature = Text(r.Nature, 255, key + "Nature");
            if (nature is null) errors.Add(new FieldError(key + "Nature", "Enter the nature of the liability (e.g. housing loan)."));
            liabilities.Add((r.Id, new SalnLiability
            {
                Nature = nature ?? "",
                NameOfCreditor = Text(r.NameOfCreditor, 255, key + "NameOfCreditor"),
                OutstandingBalance = Money(r.OutstandingBalance, key + "OutstandingBalance", required: true, errors) ?? 0,
            }));
        }

        var business = new List<(int? Id, SalnBusinessInterest Row)>();
        if (!form.NoBusinessInterests)
        {
            for (var i = 0; i < form.Business.Count; i++)
            {
                var r = form.Business[i];
                if (Blank(r.NameOfEntity, r.BusinessAddress, r.NatureOfBusinessInterest, r.DateOfAcquisition)) continue;
                var key = $"Business[{i}].";
                var name = Text(r.NameOfEntity, 255, key + "NameOfEntity");
                if (name is null) errors.Add(new FieldError(key + "NameOfEntity", "Enter the name of the business or entity."));
                business.Add((r.Id, new SalnBusinessInterest
                {
                    NameOfEntity = name ?? "",
                    BusinessAddress = Text(r.BusinessAddress, 500, key + "BusinessAddress"),
                    NatureOfBusinessInterest = Text(r.NatureOfBusinessInterest, 255, key + "NatureOfBusinessInterest"),
                    DateOfAcquisition = ParseDate(r.DateOfAcquisition, key + "DateOfAcquisition", errors),
                }));
            }
        }

        var relatives = new List<(int? Id, SalnRelativeGov Row)>();
        if (!form.NoRelativesGov)
        {
            for (var i = 0; i < form.Relatives.Count; i++)
            {
                var r = form.Relatives[i];
                if (Blank(r.NameOfRelative, r.Relationship, r.Position, r.NameOfAgencyOfficeAddress)) continue;
                var key = $"Relatives[{i}].";
                var name = Upper(Text(r.NameOfRelative, 255, key + "NameOfRelative"));
                if (name is null) errors.Add(new FieldError(key + "NameOfRelative", "Enter the relative's name."));
                relatives.Add((r.Id, new SalnRelativeGov
                {
                    NameOfRelative = name ?? "",
                    Relationship = Text(r.Relationship, 100, key + "Relationship"),
                    Position = Text(r.Position, 150, key + "Position"),
                    NameOfAgencyOfficeAddress = Text(r.NameOfAgencyOfficeAddress, 500, key + "NameOfAgencyOfficeAddress"),
                }));
            }
        }

        foreach (var (count, name) in new[] { (children.Count, "children"), (real.Count, "real properties"), (personal.Count, "personal properties"),
                     (liabilities.Count, "liabilities"), (business.Count, "business interests"), (relatives.Count, "relatives") })
        {
            if (count > MaxRows) errors.Add(new FieldError("", $"List at most {MaxRows} {name}; attach a separate sheet for the rest."));
        }

        if (asOf is { } date && date != saln.AsOfDate
            && await db.SalnInfo.AnyAsync(s => s.UserId == userId && s.Id != salnId && s.AsOfDate == date, ct))
        {
            errors.Add(new FieldError(form.ComplianceType == SalnCompliance.Annual ? nameof(form.AnnualYear) : nameof(form.AsOfDate),
                $"You already have another SALN as of {date.ToString("MMMM d, yyyy", Inv)}."));
        }

        if (errors.Count > 0)
        {
            return ServiceResult.Fail(errors);
        }

        saln.ComplianceType = form.ComplianceType!;
        saln.AsOfDate = asOf!.Value;
        saln.DeclarantPosition = position;
        saln.DeclarantAgency = agency;
        saln.DeclarantAddress = address;
        saln.SpouseFamilyName = spouseFamily;
        saln.SpouseFirstName = spouseFirst;
        saln.SpouseMiddleInitial = spouseMi;
        saln.SpousePosition = spousePosition;
        saln.SpouseAgency = spouseAgency;
        saln.SpouseOfficeAddress = spouseAddress;
        saln.FilingType = filingType;
        saln.OtherSpouses = otherSpouses;
        saln.HasBusinessInterests = !form.NoBusinessInterests;
        saln.HasRelativesGov = !form.NoRelativesGov;
        saln.DateAccomplished = dateAccomplished;
        saln.DeclarantIdType = idType;
        saln.DeclarantIdNo = idNo;
        saln.DeclarantIdDateIssued = idIssued;
        saln.SpouseIdType = spouseIdType;
        saln.SpouseIdNo = spouseIdNo;
        saln.SpouseIdDateIssued = spouseIdIssued;

        Sync(saln.UnmarriedChildren, children, (from, to) => { to.Name = from.Name; to.DateOfBirth = from.DateOfBirth; to.Age = from.Age; });
        Sync(saln.RealProperties, real, (from, to) =>
        {
            to.Description = from.Description; to.Kind = from.Kind; to.ExactLocation = from.ExactLocation; to.AssessedValue = from.AssessedValue;
            to.CurrentFairMarketValue = from.CurrentFairMarketValue; to.AcquisitionYear = from.AcquisitionYear; to.AcquisitionMode = from.AcquisitionMode;
            to.AcquisitionCost = from.AcquisitionCost;
        });
        Sync(saln.PersonalProperties, personal, (from, to) => { to.Description = from.Description; to.YearAcquired = from.YearAcquired; to.AcquisitionCost = from.AcquisitionCost; });
        Sync(saln.Liabilities, liabilities, (from, to) => { to.Nature = from.Nature; to.NameOfCreditor = from.NameOfCreditor; to.OutstandingBalance = from.OutstandingBalance; });
        Sync(saln.BusinessInterests, business, (from, to) =>
        {
            to.NameOfEntity = from.NameOfEntity; to.BusinessAddress = from.BusinessAddress; to.NatureOfBusinessInterest = from.NatureOfBusinessInterest;
            to.DateOfAcquisition = from.DateOfAcquisition;
        });
        Sync(saln.RelativesGov, relatives, (from, to) =>
        {
            to.NameOfRelative = from.NameOfRelative; to.Relationship = from.Relationship; to.Position = from.Position;
            to.NameOfAgencyOfficeAddress = from.NameOfAgencyOfficeAddress;
        });

        saln.UpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok("SALN saved.");
    }

    /// <summary>
    /// Updates rows in place by their posted id (only ids of this SALN), adds new ones and deletes the rest,
    /// so another SALN's rows can never be touched.
    /// </summary>
    private void Sync<T>(List<T> current, List<(int? Id, T Row)> posted, Action<T, T> copy) where T : SalnDetailEntity
    {
        var byId = current.Where(x => x.Id != 0).ToDictionary(x => x.Id);
        var kept = new HashSet<int>();
        foreach (var (id, row) in posted)
        {
            if (id is int i && byId.TryGetValue(i, out var existing) && kept.Add(i))
            {
                copy(row, existing);
            }
            else
            {
                row.Id = 0;
                current.Add(row);
            }
        }

        foreach (var stale in byId.Values.Where(x => !kept.Contains(x.Id)).ToList())
        {
            current.Remove(stale);
            db.Remove(stale);
        }
    }

    // ------------------------------------------------------------------ status

    public async Task<ServiceResult> SubmitAsync(int userId, int salnId, CancellationToken ct = default)
    {
        var saln = await Query(tracking: true).FirstOrDefaultAsync(s => s.Id == salnId && s.UserId == userId, ct);
        if (saln is null) return ServiceResult.Fail("SALN not found.");
        if (saln.Status == SalnStatuses.Submitted) return ServiceResult.Ok("This SALN is already submitted.");

        var missing = Missing(saln);
        if (missing.Count > 0)
        {
            return ServiceResult.Fail("Before submitting, fill in: " + string.Join("; ", missing) + ".");
        }

        saln.Status = SalnStatuses.Submitted;
        saln.SubmittedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok($"SALN as of {saln.AsOfDate.ToString("MMMM d, yyyy", Inv)} submitted to HR. Download it, print it and sign it before the person administering the oath.");
    }

    public async Task<ServiceResult> DeleteAsync(int userId, int salnId, CancellationToken ct = default)
    {
        var saln = await db.SalnInfo.FirstOrDefaultAsync(s => s.Id == salnId && s.UserId == userId, ct);
        if (saln is null) return ServiceResult.Fail("SALN not found.");
        if (saln.Status != SalnStatuses.Draft) return ServiceResult.Fail("A submitted SALN cannot be deleted.");

        db.SalnInfo.Remove(saln);
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok($"Draft SALN as of {saln.AsOfDate.ToString("MMMM d, yyyy", Inv)} deleted.");
    }

    public async Task<ServiceResult> ReturnAsync(int employeeId, int salnId, CancellationToken ct = default)
    {
        var saln = await db.SalnInfo.FirstOrDefaultAsync(s => s.Id == salnId && s.UserId == employeeId, ct);
        if (saln is null) return ServiceResult.Fail("SALN not found.");
        if (saln.Status != SalnStatuses.Submitted) return ServiceResult.Fail("Only a submitted SALN can be returned.");

        saln.Status = SalnStatuses.Draft;
        saln.SubmittedAt = null;
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok("SALN returned to the employee as a draft.");
    }

    public IReadOnlyList<string> Missing(SalnInfo s)
    {
        var missing = new List<string>();
        if (NameText.Clean(s.DeclarantPosition) is null) missing.Add("your position");
        if (NameText.Clean(s.DeclarantAgency) is null) missing.Add("your agency/office");
        if (NameText.Clean(s.DeclarantAddress) is null) missing.Add("your office address");
        if (!SalnFilingTypes.IsValid(s.FilingType)) missing.Add("filing type (joint, separate or not applicable)");
        if (s.FilingType is SalnFilingTypes.Joint or SalnFilingTypes.Separate)
        {
            if (NameText.Clean(s.SpouseFamilyName) is null || NameText.Clean(s.SpouseFirstName) is null) missing.Add("spouse's name");
            if (NameText.Clean(s.SpousePosition) is null || NameText.Clean(s.SpouseAgency) is null) missing.Add("spouse's position and agency");
        }

        if (s.HasBusinessInterests && s.BusinessInterests.Count == 0) missing.Add("business interests, or tick “I/We do not have any”");
        if (s.HasRelativesGov && s.RelativesGov.Count == 0) missing.Add("relatives in government, or tick “I/We do not know of any”");
        if (s.DateAccomplished is null) missing.Add("date accomplished");
        if (NameText.Clean(s.DeclarantIdType) is null || NameText.Clean(s.DeclarantIdNo) is null || NameText.Clean(s.DeclarantIdDateIssued) is null)
        {
            missing.Add("your government-issued ID (type, number and date issued)");
        }

        if (s.FilingType == SalnFilingTypes.Joint
            && (NameText.Clean(s.SpouseIdType) is null || NameText.Clean(s.SpouseIdNo) is null || NameText.Clean(s.SpouseIdDateIssued) is null))
        {
            missing.Add("spouse's government-issued ID (joint filing)");
        }

        return missing;
    }

    // ------------------------------------------------------------------ form <-> entity

    public SalnForm ToForm(SalnInfo s) => new()
    {
        ComplianceType = s.ComplianceType,
        AnnualYear = s.AsOfDate.Year.ToString(Inv),
        AsOfDate = s.AsOfDate.ToString("yyyy-MM-dd", Inv),
        DeclarantPosition = s.DeclarantPosition,
        DeclarantAgency = s.DeclarantAgency,
        DeclarantAddress = s.DeclarantAddress,
        SpouseFamilyName = s.SpouseFamilyName,
        SpouseFirstName = s.SpouseFirstName,
        SpouseMiddleInitial = s.SpouseMiddleInitial,
        SpousePosition = s.SpousePosition,
        SpouseAgency = s.SpouseAgency,
        SpouseOfficeAddress = s.SpouseOfficeAddress,
        FilingType = s.FilingType,
        OtherSpousesNotApplicable = s.OtherSpouses is null,
        OtherSpouses = s.OtherSpouses,
        NoBusinessInterests = !s.HasBusinessInterests,
        NoRelativesGov = !s.HasRelativesGov,
        DateAccomplished = s.DateAccomplished?.ToString("yyyy-MM-dd", Inv),
        DeclarantIdType = s.DeclarantIdType,
        DeclarantIdNo = s.DeclarantIdNo,
        DeclarantIdDateIssued = s.DeclarantIdDateIssued,
        SpouseIdType = s.SpouseIdType,
        SpouseIdNo = s.SpouseIdNo,
        SpouseIdDateIssued = s.SpouseIdDateIssued,
        Children = [.. s.UnmarriedChildren.Select(c => new SalnChildRow { Id = c.Id, Name = c.Name, DateOfBirth = c.DateOfBirth.ToString("yyyy-MM-dd", Inv) })],
        Real = [.. s.RealProperties.Select(r => new SalnRealRow
        {
            Id = r.Id, Description = r.Description, Kind = r.Kind, ExactLocation = r.ExactLocation,
            AssessedValue = Amount(r.AssessedValue), CurrentFairMarketValue = Amount(r.CurrentFairMarketValue),
            AcquisitionYear = r.AcquisitionYear, AcquisitionMode = r.AcquisitionMode, AcquisitionCost = Amount(r.AcquisitionCost),
        })],
        Personal = [.. s.PersonalProperties.Select(p => new SalnPersonalRow
        {
            Id = p.Id, Description = p.Description, YearAcquired = p.YearAcquired, AcquisitionCost = Amount(p.AcquisitionCost),
        })],
        Liabilities = [.. s.Liabilities.Select(l => new SalnLiabilityRow
        {
            Id = l.Id, Nature = l.Nature, NameOfCreditor = l.NameOfCreditor, OutstandingBalance = Amount(l.OutstandingBalance),
        })],
        Business = [.. s.BusinessInterests.Select(b => new SalnBusinessRow
        {
            Id = b.Id, NameOfEntity = b.NameOfEntity, BusinessAddress = b.BusinessAddress, NatureOfBusinessInterest = b.NatureOfBusinessInterest,
            DateOfAcquisition = b.DateOfAcquisition?.ToString("yyyy-MM-dd", Inv),
        })],
        Relatives = [.. s.RelativesGov.Select(r => new SalnRelativeRow
        {
            Id = r.Id, NameOfRelative = r.NameOfRelative, Relationship = r.Relationship, Position = r.Position,
            NameOfAgencyOfficeAddress = r.NameOfAgencyOfficeAddress,
        })],
    };

    // ------------------------------------------------------------------ parsing helpers

    private DateOnly? ParseAsOf(SalnForm form, List<FieldError> errors)
    {
        var compliance = form.ComplianceType;
        if (!SalnCompliance.IsValid(compliance))
        {
            errors.Add(new FieldError(nameof(SalnForm.ComplianceType), "Choose assumption of office, annual filing or exit."));
            return null;
        }

        var today = clock.Today;
        if (compliance == SalnCompliance.Annual)
        {
            if (!int.TryParse(NameText.Clean(form.AnnualYear), NumberStyles.None, Inv, out var year) || year < 1990 || year > today.Year)
            {
                errors.Add(new FieldError(nameof(SalnForm.AnnualYear), $"Enter a year from 1990 to {today.Year}."));
                return null;
            }

            return new DateOnly(year, 12, 31);
        }

        var date = ParseDate(form.AsOfDate, nameof(SalnForm.AsOfDate), errors);
        if (date is null)
        {
            if (NameText.Clean(form.AsOfDate) is null) errors.Add(new FieldError(nameof(SalnForm.AsOfDate), "Enter the date."));
            return null;
        }

        if (date.Value > today.AddYears(1))
        {
            errors.Add(new FieldError(nameof(SalnForm.AsOfDate), "The date is too far in the future."));
            return null;
        }

        return date;
    }

    private static DateOnly? ParseDate(string? value, string field, List<FieldError> errors)
    {
        var text = NameText.Clean(value);
        if (text is null) return null;
        if (DateOnly.TryParseExact(text, ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy"], Inv, DateTimeStyles.None, out var date) && date.Year >= 1900)
        {
            return date;
        }

        errors.Add(new FieldError(field, "Enter a valid date."));
        return null;
    }

    /// <summary>Peso amount: commas, spaces and ₱ are allowed; at most 13 digits before the point.</summary>
    private static decimal? Money(string? value, string field, bool required, List<FieldError> errors)
    {
        var text = NameText.Clean(value)?.Replace(",", "", StringComparison.Ordinal).Replace("₱", "", StringComparison.Ordinal)
            .Replace("PHP", "", StringComparison.OrdinalIgnoreCase).Replace(" ", "", StringComparison.Ordinal);
        if (string.IsNullOrEmpty(text))
        {
            if (required) errors.Add(new FieldError(field, "Enter the amount (0 if none)."));
            return null;
        }

        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, Inv, out var amount) || amount >= 10_000_000_000_000m)
        {
            errors.Add(new FieldError(field, "Enter an amount like 1,250,000.00."));
            return null;
        }

        return Math.Round(amount, 2);
    }

    private static string? Year(string? value, string field, DateOnly asOf, List<FieldError> errors)
    {
        var text = NameText.Clean(value);
        if (text is null) return null;
        if (!int.TryParse(text, NumberStyles.None, Inv, out var year) || year < 1900 || year > asOf.Year)
        {
            errors.Add(new FieldError(field, $"Enter a year from 1900 to {asOf.Year}."));
            return text.Length > 10 ? text[..10] : text;
        }

        return year.ToString(Inv);
    }

    private static bool Blank(params string?[] values) => values.All(v => string.IsNullOrWhiteSpace(v));

    private static string? Upper(string? value) => value?.ToUpperInvariant();

    private static string? Initial(string? middleName) =>
        NameText.Clean(middleName) is { } m ? char.ToUpperInvariant(m[0]) + "." : null;

    private static string? Truncate(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max];

    private static string? Amount(decimal? value) => value?.ToString("#,##0.00", Inv);

    public static int AgeOn(DateOnly born, DateOnly on)
    {
        var age = on.Year - born.Year;
        if (on < born.AddYears(age)) age--;
        return age;
    }
}
