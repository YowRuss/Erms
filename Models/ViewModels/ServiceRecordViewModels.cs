using Erms.Models.Entities;
using Erms.Services.Staff;

namespace Erms.Models.ViewModels;

/// <summary>
/// An employee's service record as posted. Every value is text so a failed save shows exactly what was typed;
/// ServiceRecordService parses and validates it. Input names match these properties (Rows[0].Designation, ...).
/// </summary>
public sealed class ServiceRecordForm
{
    public List<ServiceRecordRowForm> Rows { get; set; } = [];
}

public sealed class ServiceRecordRowForm
{
    public int? Id { get; set; }

    /// <summary>yyyy-MM-dd.</summary>
    public string? DateFrom { get; set; }

    /// <summary>yyyy-MM-dd; blank means the appointment is still running and prints as "Present".</summary>
    public string? DateTo { get; set; }

    /// <summary>
    /// The chosen plantilla position, or blank for the "Other" path where Designation is typed.
    /// A string so a value the server rejects is echoed back exactly as posted.
    /// </summary>
    public string? PositionId { get; set; }

    /// <summary>Only read when PositionId is blank; otherwise the position's own name is snapshotted.</summary>
    public string? Designation { get; set; }
    public string? Status { get; set; }

    /// <summary>The salary as it prints in the Salary column.</summary>
    public string? Salary { get; set; }

    public string? StationPlace { get; set; }
    public string? Branch { get; set; }
    public string? LeaveWithoutPay { get; set; }
    public string? SeparationDate { get; set; }
    public string? SeparationCause { get; set; }
    public string? Remarks { get; set; }
}

/// <summary>One choice in the Designation column: a plantilla position, labelled as the form shows it.</summary>
public sealed record ServiceRecordPositionOption(int Id, string Name, string Label);

/// <summary>Name and birth details printed above the table; they come from the employee's account and PDS.</summary>
public sealed record ServiceRecordSubject(string Surname, string GivenName, string? MiddleInitial, string? Suffix,
    DateOnly? DateOfBirth, string? PlaceOfBirth)
{
    public string FullName => $"{GivenName} {(MiddleInitial is null ? "" : MiddleInitial + " ")}{Surname}{(Suffix is null ? "" : " " + Suffix)}";
}

/// <summary>The service record page: editable for HR, read-only for the employee.</summary>
public sealed class ServiceRecordEditViewModel
{
    public required ServiceRecordForm Form { get; init; }
    public required ServiceRecordSubject Subject { get; init; }
    public bool ReadOnly { get; init; }
    public DateTime? UpdatedAt { get; init; }

    /// <summary>What the printed form still needs (date of birth, place of birth, a signatory).</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];

    /// <summary>The plantilla positions offered in the Designation column, in the order they are listed.</summary>
    public IReadOnlyList<ServiceRecordPositionOption> Positions { get; init; } = [];

    public required string PreviewUrl { get; init; }
    public required string BackUrl { get; init; }
    public required string BackLabel { get; init; }

    /// <summary>Form post URL (null when read-only).</summary>
    public string? SaveUrl { get; init; }

    /// <summary>Where HR edits the printed wording; null for employees.</summary>
    public string? TemplateUrl { get; init; }

    /// <summary>The form holds values posted back after a failed save.</summary>
    public bool HasPostedValues { get; init; }

    /// <summary>HR page: the employee this record belongs to.</summary>
    public StaffIdentity? Employee { get; init; }
}

/// <summary>The wording printed on every Service Record, as posted.</summary>
public sealed class ServiceRecordTemplateForm
{
    public string? Line1 { get; set; }
    public string? Line2 { get; set; }
    public string? Line3 { get; set; }
    public string? Line4 { get; set; }
    public string? Line5 { get; set; }
    public string? Title { get; set; }
    public string? NameNote { get; set; }
    public string? CertificationText { get; set; }
    public string? IssuedText { get; set; }
    public string? NothingFollows { get; set; }
    public string? CertifiedCorrect { get; set; }
    public string? SealNote { get; set; }
    public string? SignatoryName { get; set; }
    public string? SignatoryPosition { get; set; }
    public string? PreparedBy { get; set; }
    public bool UseDitto { get; set; }
}

public sealed class ServiceRecordTemplateViewModel
{
    public required ServiceRecordTemplateForm Form { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public string? UpdatedBy { get; init; }

    /// <summary>A sample Service Record drawn with the saved wording.</summary>
    public required string PreviewUrl { get; init; }
}

/// <summary>The filled Service Record drawn page by page, before downloading the workbook.</summary>
public sealed class ServiceRecordPreviewViewModel
{
    public required string Heading { get; init; }
    public required string Subtitle { get; init; }
    public required string FileName { get; init; }
    public required string DownloadUrl { get; init; }
    public required string BackUrl { get; init; }
    public required string BackLabel { get; init; }
    public required Services.Common.XlsxPreviewResult Preview { get; init; }
    public XlsxPreviewViewModel ToPreviewPage() => new()
    {
        Heading = Heading,
        Subtitle = Subtitle,
        Icon = "history",
        FileName = FileName,
        DownloadUrl = DownloadUrl,
        BackUrl = BackUrl,
        BackLabel = BackLabel,
        Preview = Preview,
        FallbackNote = "The Service Record file is ready all the same. Use Download Excel to save it.",
    };
}
