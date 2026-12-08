using System.ComponentModel.DataAnnotations;
using Erms.Models.Constants;
using Erms.Services.Common;
using Erms.Services.MasterData;

namespace Erms.Models.ViewModels;

// ---------------- Positions ----------------

public sealed class PositionInputModel
{
    public int? Id { get; set; }

    [Required(ErrorMessage = "Position name is required.")]
    [StringLength(150, ErrorMessage = "Position name must be 150 characters or fewer.")]
    [Display(Name = "Position name")]
    public string PositionName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Choose a category.")]
    public string Category { get; set; } = PositionCategories.Teaching;

    [Range(1, 33, ErrorMessage = "Salary grade must be between 1 and 33.")]
    [Display(Name = "Salary grade")]
    public int SalaryGrade { get; set; } = 1;
}

public sealed class PositionQuery
{
    public string? Search { get; set; }
    public string? Category { get; set; }
    public int Page { get; set; } = 1;
}

public sealed class PositionIndexViewModel
{
    public required PositionQuery Query { get; init; }
    public required PagedResult<PositionListItem> Results { get; init; }
    public PositionInputModel Form { get; init; } = new();
    public bool OpenModal { get; init; }
}

// ---------------- Learning Areas ----------------

public sealed class LearningAreaInputModel
{
    public int? Id { get; set; }

    [Required(ErrorMessage = "Learning area name is required.")]
    [StringLength(150, ErrorMessage = "Name must be 150 characters or fewer.")]
    public string Name { get; set; } = string.Empty;
}

public sealed class LearningAreaIndexViewModel
{
    public string? Search { get; init; }
    public required PagedResult<LearningAreaListItem> Results { get; init; }
    public LearningAreaInputModel Form { get; init; } = new();
    public bool OpenModal { get; init; }
}

// ---------------- Holidays ----------------

public sealed class HolidayInputModel
{
    public int? Id { get; set; }

    [Required(ErrorMessage = "Date is required.")]
    [DataType(DataType.Date)]
    [Display(Name = "Date")]
    public DateOnly? HolidayDate { get; set; }

    [Required(ErrorMessage = "Holiday name is required.")]
    [StringLength(150, ErrorMessage = "Name must be 150 characters or fewer.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Choose a type.")]
    [Display(Name = "Type")]
    public string HolidayType { get; set; } = HolidayTypes.Regular;
}

public sealed class HolidayIndexViewModel
{
    public required int Year { get; init; }
    public string? Type { get; init; }
    public required IReadOnlyList<HolidayListItem> Holidays { get; init; }
    public required IReadOnlyList<CalendarMonth> Months { get; init; }
    public required DateOnly Today { get; init; }
    public HolidayInputModel Form { get; init; } = new();
    public bool OpenModal { get; init; }
}

public sealed record CalendarMonth(int Year, int Month, IReadOnlyList<IReadOnlyList<CalendarDay?>> Weeks)
{
    public string Title => new DateOnly(Year, Month, 1).ToString("MMMM");
}

public sealed record CalendarDay(DateOnly Date, IReadOnlyList<HolidayListItem> Holidays)
{
    public bool IsWeekend => Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
}

// ---------------- Reference data ----------------

public sealed class ReferenceDataViewModel
{
    public required ReferenceDataCounts Counts { get; init; }
    public bool CanImport { get; init; }
    /// <summary>Full path of the PSGC JSON folder (Psgc:JsonFolder) and which of its four files are missing.</summary>
    public string PsgcJsonFolder { get; init; } = string.Empty;
    public IReadOnlyList<string> PsgcJsonMissing { get; init; } = [];
}
