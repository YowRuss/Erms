using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Erms.Services.Common;

/// <summary>Global rule: personal and master-data names are saved UPPERCASE (Ñ preserved).</summary>
public static partial class NameText
{
    /// <summary>Trims, collapses inner whitespace, NFC-normalises (so N + combining tilde becomes Ñ) and upper-cases.</summary>
    public static string? ToUpperName(string? value)
    {
        var clean = Clean(value);
        return clean?.ToUpperInvariant();
    }

    /// <summary>Same as <see cref="ToUpperName"/> but returns "" for blank input.</summary>
    public static string ToUpperNameOrEmpty(string? value) => ToUpperName(value) ?? string.Empty;

    /// <summary>Trim + collapse whitespace + NFC; preserves case. Null when blank.</summary>
    public static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Normalize(NormalizationForm.FormC);
        return MultiSpace().Replace(normalized.Trim(), " ");
    }

    public static string FullName(string firstName, string? middleName, string lastName, string? suffix = null)
    {
        var middleInitial = string.IsNullOrWhiteSpace(middleName) ? null : $"{middleName.Trim()[0]}.";
        return string.Join(' ', new[] { firstName, middleInitial, lastName, suffix }
            .Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpace();
}

/// <summary>Global rule: "PHP 1,500,000.00" / "₱1 500 000" → 1500000.00m.</summary>
public static partial class CurrencyParser
{
    public static bool TryParse(string? input, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        // Drop currency words/symbols together with a trailing abbreviation dot ("Php.", "P.").
        var withoutSymbols = CurrencyToken().Replace(input, string.Empty);
        var stripped = NonNumeric().Replace(withoutSymbols, string.Empty);
        return stripped.Length > 0
               && decimal.TryParse(stripped, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                   CultureInfo.InvariantCulture, out value);
    }

    public static decimal ParseOrZero(string? input) => TryParse(input, out var v) ? v : 0m;

    [GeneratedRegex(@"[\p{L}\p{Sc}]+\.?")]
    private static partial Regex CurrencyToken();

    // Keep digits, the decimal point and a minus sign; drop commas and spaces.
    [GeneratedRegex(@"[^\d.\-]")]
    private static partial Regex NonNumeric();
}

/// <summary>Global export formatting: dd/MM/yyyy dates and "N/A" for blanks.</summary>
public static class ExportFormat
{
    public const string NotApplicable = "N/A";

    public static string Date(DateOnly? date) =>
        date?.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture) ?? NotApplicable;

    public static string Date(DateTime? date) =>
        date?.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture) ?? NotApplicable;

    public static string Text(string? value) =>
        string.IsNullOrWhiteSpace(value) ? NotApplicable : value.Trim();

    public static string Money(decimal? value) =>
        value?.ToString("#,##0.00", CultureInfo.InvariantCulture) ?? NotApplicable;
}
