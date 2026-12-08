using System.ComponentModel.DataAnnotations;

namespace Erms.Models.Entities;

// Sworn Statement of Assets, Liabilities and Net Worth (2025 SALN Form, CSC Resolution No. 2500632).
// One SalnInfo per user per "as of" date; detail tables cascade from SalnInfo, which cascades from Users.

/// <summary>Table: SalnInfo.</summary>
public class SalnInfo : IUserOwned, IHasTimestamps
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }

    /// <summary>"Compliance for": Assumption (of office), Annual (filing) or Exit. See SalnCompliance.</summary>
    [MaxLength(15)] public string ComplianceType { get; set; } = "Annual";

    /// <summary>31 December of the year for annual filing; the assumption or exit date otherwise.</summary>
    public DateOnly AsOfDate { get; set; }

    // Declarant (the name comes from the account).
    [MaxLength(150)] public string? DeclarantPosition { get; set; }
    [MaxLength(255)] public string? DeclarantAgency { get; set; }

    /// <summary>Declarant's office address.</summary>
    [MaxLength(500)] public string? DeclarantAddress { get; set; }

    // Spouse. Position, agency and address only if the spouse is a public official or employee.
    [MaxLength(100)] public string? SpouseFamilyName { get; set; }
    [MaxLength(100)] public string? SpouseFirstName { get; set; }
    [MaxLength(10)] public string? SpouseMiddleInitial { get; set; }
    [MaxLength(150)] public string? SpousePosition { get; set; }
    [MaxLength(255)] public string? SpouseAgency { get; set; }
    [MaxLength(500)] public string? SpouseOfficeAddress { get; set; }

    /// <summary>"Joint Filing", "Separate Filing" or "Not Applicable".</summary>
    [MaxLength(30)] public string? FilingType { get; set; }

    /// <summary>Names of other spouses (multiple marriages), one per line; null = Not Applicable.</summary>
    [MaxLength(500)] public string? OtherSpouses { get; set; }

    /// <summary>False when "I/We do not have any business interest or financial connection" is ticked.</summary>
    public bool HasBusinessInterests { get; set; } = true;

    /// <summary>False when "I/We do not know of any relative/s in the government service" is ticked.</summary>
    public bool HasRelativesGov { get; set; } = true;

    /// <summary>"Date:" above the signatures.</summary>
    public DateOnly? DateAccomplished { get; set; }

    [MaxLength(100)] public string? DeclarantIdType { get; set; }
    [MaxLength(100)] public string? DeclarantIdNo { get; set; }
    [MaxLength(100)] public string? DeclarantIdDateIssued { get; set; }

    /// <summary>Spouse's ID, needed for joint filing (the spouse signs too).</summary>
    [MaxLength(100)] public string? SpouseIdType { get; set; }
    [MaxLength(100)] public string? SpouseIdNo { get; set; }
    [MaxLength(100)] public string? SpouseIdDateIssued { get; set; }

    /// <summary>"Draft" or "Submitted".</summary>
    [MaxLength(15)] public string Status { get; set; } = "Draft";

    public DateTime? SubmittedAt { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<SalnUnmarriedChild> UnmarriedChildren { get; set; } = [];
    public List<SalnRealProperty> RealProperties { get; set; } = [];
    public List<SalnPersonalProperty> PersonalProperties { get; set; } = [];
    public List<SalnLiability> Liabilities { get; set; } = [];
    public List<SalnBusinessInterest> BusinessInterests { get; set; } = [];
    public List<SalnRelativeGov> RelativesGov { get; set; } = [];
}

public abstract class SalnDetailEntity
{
    public int Id { get; set; }
    public int SalnInfoId { get; set; }
    public SalnInfo? SalnInfo { get; set; }
}

/// <summary>Table: SalnUnmarriedChildren. Only children below 18 as of the SALN date (validated in the SALN service).</summary>
public class SalnUnmarriedChild : SalnDetailEntity
{
    [MaxLength(150)] public string Name { get; set; } = string.Empty;
    public DateOnly DateOfBirth { get; set; }
    public int Age { get; set; }
}

/// <summary>Table: SalnRealProperties.</summary>
public class SalnRealProperty : SalnDetailEntity
{
    [MaxLength(255)] public string Description { get; set; } = string.Empty;
    [MaxLength(100)] public string? Kind { get; set; }
    [MaxLength(500)] public string? ExactLocation { get; set; }

    /// <summary>As found in the Tax Declaration, if available.</summary>
    public decimal? AssessedValue { get; set; }
    public decimal? CurrentFairMarketValue { get; set; }
    [MaxLength(10)] public string? AcquisitionYear { get; set; }
    [MaxLength(100)] public string? AcquisitionMode { get; set; }
    public decimal AcquisitionCost { get; set; }
}

/// <summary>Table: SalnPersonalProperties.</summary>
public class SalnPersonalProperty : SalnDetailEntity
{
    [MaxLength(255)] public string Description { get; set; } = string.Empty;
    [MaxLength(10)] public string? YearAcquired { get; set; }
    public decimal AcquisitionCost { get; set; }
}

/// <summary>Table: SalnLiabilities.</summary>
public class SalnLiability : SalnDetailEntity
{
    [MaxLength(255)] public string Nature { get; set; } = string.Empty;
    [MaxLength(255)] public string? NameOfCreditor { get; set; }
    public decimal OutstandingBalance { get; set; }
}

/// <summary>Table: SalnBusinessInterests.</summary>
public class SalnBusinessInterest : SalnDetailEntity
{
    [MaxLength(255)] public string NameOfEntity { get; set; } = string.Empty;
    [MaxLength(500)] public string? BusinessAddress { get; set; }
    [MaxLength(255)] public string? NatureOfBusinessInterest { get; set; }
    public DateOnly? DateOfAcquisition { get; set; }
}

/// <summary>Table: SalnRelativesGov.</summary>
public class SalnRelativeGov : SalnDetailEntity
{
    [MaxLength(255)] public string NameOfRelative { get; set; } = string.Empty;
    [MaxLength(100)] public string? Relationship { get; set; }
    [MaxLength(150)] public string? Position { get; set; }
    [MaxLength(500)] public string? NameOfAgencyOfficeAddress { get; set; }
}