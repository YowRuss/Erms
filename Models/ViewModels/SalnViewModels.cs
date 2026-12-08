using Erms.Models.Entities;
using Erms.Services.Staff;

namespace Erms.Models.ViewModels;

/// <summary>
/// The SALN form as posted. Every value is text so a failed save shows exactly what was typed;
/// SalnService parses and validates it. Input names match these properties (Real[0].AcquisitionCost, ...).
/// </summary>
public sealed class SalnForm
{
    public string? ComplianceType { get; set; }

    /// <summary>Year for annual filing (as of December 31 of that year).</summary>
    public string? AnnualYear { get; set; }

    /// <summary>yyyy-MM-dd, for assumption of office or exit.</summary>
    public string? AsOfDate { get; set; }

    public string? DeclarantPosition { get; set; }
    public string? DeclarantAgency { get; set; }
    public string? DeclarantAddress { get; set; }

    public string? SpouseFamilyName { get; set; }
    public string? SpouseFirstName { get; set; }
    public string? SpouseMiddleInitial { get; set; }
    public string? SpousePosition { get; set; }
    public string? SpouseAgency { get; set; }
    public string? SpouseOfficeAddress { get; set; }

    public string? FilingType { get; set; }

    /// <summary>"Not Applicable" for multiple marriages.</summary>
    public bool OtherSpousesNotApplicable { get; set; }
    public string? OtherSpouses { get; set; }

    public bool NoBusinessInterests { get; set; }
    public bool NoRelativesGov { get; set; }

    public string? DateAccomplished { get; set; }
    public string? DeclarantIdType { get; set; }
    public string? DeclarantIdNo { get; set; }
    public string? DeclarantIdDateIssued { get; set; }
    public string? SpouseIdType { get; set; }
    public string? SpouseIdNo { get; set; }
    public string? SpouseIdDateIssued { get; set; }

    public List<SalnChildRow> Children { get; set; } = [];
    public List<SalnRealRow> Real { get; set; } = [];
    public List<SalnPersonalRow> Personal { get; set; } = [];
    public List<SalnLiabilityRow> Liabilities { get; set; } = [];
    public List<SalnBusinessRow> Business { get; set; } = [];
    public List<SalnRelativeRow> Relatives { get; set; } = [];
}

public sealed class SalnChildRow
{
    public int? Id { get; set; }
    public string? Name { get; set; }
    public string? DateOfBirth { get; set; }
}

public sealed class SalnRealRow
{
    public int? Id { get; set; }
    public string? Description { get; set; }
    public string? Kind { get; set; }
    public string? ExactLocation { get; set; }
    public string? AssessedValue { get; set; }
    public string? CurrentFairMarketValue { get; set; }
    public string? AcquisitionYear { get; set; }
    public string? AcquisitionMode { get; set; }
    public string? AcquisitionCost { get; set; }
}

public sealed class SalnPersonalRow
{
    public int? Id { get; set; }
    public string? Description { get; set; }
    public string? YearAcquired { get; set; }
    public string? AcquisitionCost { get; set; }
}

public sealed class SalnLiabilityRow
{
    public int? Id { get; set; }
    public string? Nature { get; set; }
    public string? NameOfCreditor { get; set; }
    public string? OutstandingBalance { get; set; }
}

public sealed class SalnBusinessRow
{
    public int? Id { get; set; }
    public string? NameOfEntity { get; set; }
    public string? BusinessAddress { get; set; }
    public string? NatureOfBusinessInterest { get; set; }
    public string? DateOfAcquisition { get; set; }
}

public sealed class SalnRelativeRow
{
    public int? Id { get; set; }
    public string? NameOfRelative { get; set; }
    public string? Relationship { get; set; }
    public string? Position { get; set; }
    public string? NameOfAgencyOfficeAddress { get; set; }
}

/// <summary>Declarant's name as printed on the SALN (from the account).</summary>
public sealed record SalnDeclarant(string FamilyName, string FirstName, string? MiddleInitial, string? Suffix)
{
    public string FullName => $"{FirstName} {(MiddleInitial is null ? "" : MiddleInitial + " ")}{FamilyName}{(Suffix is null ? "" : " " + Suffix)}";
}

/// <summary>Subtotals as on the form: assets at acquisition cost, net worth = total assets − total liabilities.</summary>
public sealed record SalnTotals(decimal RealProperties, decimal PersonalProperties, decimal Liabilities)
{
    public decimal Assets => RealProperties + PersonalProperties;
    public decimal NetWorth => Assets - Liabilities;

    public static SalnTotals Of(SalnInfo s) => new(
        s.RealProperties.Sum(r => r.AcquisitionCost),
        s.PersonalProperties.Sum(p => p.AcquisitionCost),
        s.Liabilities.Sum(l => l.OutstandingBalance));
}

/// <summary>My SALN list (employee).</summary>
public sealed class SalnListViewModel
{
    public required IReadOnlyList<SalnFilingRow> Filings { get; init; }

    /// <summary>Default year for a new annual SALN (last year).</summary>
    public required int SuggestedYear { get; init; }

    public required int CurrentYear { get; init; }
    public SalnForm? Start { get; init; }
}

/// <summary>The SALN page: editable for the employee's draft, read-only once submitted and for HR.</summary>
public sealed class SalnEditViewModel
{
    public required int SalnId { get; init; }
    public required SalnForm Form { get; init; }
    public required SalnDeclarant Declarant { get; init; }
    public required string Status { get; init; }
    public bool ReadOnly { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public DateTime UpdatedAt { get; init; }

    /// <summary>What still has to be filled in before the SALN can be submitted.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];

    public required string PreviewUrl { get; init; }
    public required string BackUrl { get; init; }
    public required string BackLabel { get; init; }

    /// <summary>Form post URL (null when read-only). The submit button posts here too, with go=submit.</summary>
    public string? SaveUrl { get; init; }
    public string? DeleteUrl { get; init; }

    /// <summary>The form holds values posted back after a failed save (the unsaved-changes guard starts armed).</summary>
    public bool HasPostedValues { get; init; }

    /// <summary>HR: send a submitted SALN back to the employee as a draft.</summary>
    public string? ReturnUrl { get; init; }

    /// <summary>HR page: the employee whose SALN this is (header above the form).</summary>
    public StaffIdentity? Employee { get; init; }
}

/// <summary>The filled SALN drawn like the printed form, before downloading the Word file.</summary>
public sealed class SalnPreviewViewModel
{
    public required SalnInfo Saln { get; init; }
    public required SalnDeclarant Declarant { get; init; }
    public required string FileName { get; init; }
    public required string DownloadUrl { get; init; }
    public required string BackUrl { get; init; }
    public required string BackLabel { get; init; }
}