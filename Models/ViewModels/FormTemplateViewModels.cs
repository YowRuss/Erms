using Erms.Models.Entities;

namespace Erms.Models.ViewModels;

/// <summary>What the signatories page posts. Strings, so a bad value is shown back as typed.</summary>
public sealed class FormTemplateForm
{
    public string? OfficeDepartment { get; set; }
    public string? CertifierName { get; set; }
    public string? CertifierPosition { get; set; }
    public string? RecommenderName { get; set; }
    public string? RecommenderPosition { get; set; }
    public string? ApproverShortName { get; set; }
    public string? ApproverShortPosition { get; set; }
    public string? ApproverLongName { get; set; }
    public string? ApproverLongPosition { get; set; }

    public static FormTemplateForm From(OfficialFormTemplate t) => new()
    {
        OfficeDepartment = t.OfficeDepartment,
        CertifierName = t.CertifierName,
        CertifierPosition = t.CertifierPosition,
        RecommenderName = t.RecommenderName,
        RecommenderPosition = t.RecommenderPosition,
        ApproverShortName = t.ApproverShortName,
        ApproverShortPosition = t.ApproverShortPosition,
        ApproverLongName = t.ApproverLongName,
        ApproverLongPosition = t.ApproverLongPosition,
    };
}

/// <summary>The signatories page, shared by the Leave form and the CTO form.</summary>
public sealed class FormTemplateViewModel
{
    public required FormTemplateForm Form { get; init; }

    /// <summary>"CS Form No. 6" or "HRDS-PAD Form No. 08".</summary>
    public required string FormName { get; init; }
    public required string Heading { get; init; }
    public required string Intro { get; init; }
    public required string Icon { get; init; }

    /// <summary>What the two approver blocks are called on this particular form.</summary>
    public required string ShortApproverLabel { get; init; }
    public required string LongApproverLabel { get; init; }

    /// <summary>What the certifier is certifying, which differs between the two forms.</summary>
    public required string CertifierLabel { get; init; }

    public required string SaveUrl { get; init; }
    public required string PreviewUrl { get; init; }
    public required string BackUrl { get; init; }
    public required string BackLabel { get; init; }

    public string? UpdatedBy { get; init; }
    public DateTime? UpdatedAt { get; init; }

    /// <summary>True while the form has never been saved: the page is showing the school's own defaults.</summary>
    public bool IsDefault => UpdatedAt is null;
}