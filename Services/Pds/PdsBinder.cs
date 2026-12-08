using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Erms.Services.Common;

namespace Erms.Services.Pds;

/// <summary>
/// Moves PDS values between entities and posted form dictionaries using <see cref="PdsSchema"/>.
/// Validation messages are written here (not by MVC), keyed exactly like the inputs: Prefix[Field] or Prefix[i][Field].
/// </summary>
public static class PdsBinder
{
    private static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> Props = new();
    private static readonly ConcurrentDictionary<PropertyInfo, bool> NullableStrings = new();

    public static PropertyInfo? Prop(Type type, string name) =>
        Props.GetOrAdd((type, name), k => k.Item1.GetProperty(k.Item2, BindingFlags.Public | BindingFlags.Instance));

    // ------------------------------------------------------------------ entity → form

    /// <summary>Value for an input: dates yyyy-MM-dd, money 1,234.50, booleans true/false.</summary>
    public static string? Format(object? entity, PdsField field)
    {
        if (entity is null)
        {
            return null;
        }

        var prop = Prop(entity.GetType(), field.Name);
        return prop is null ? null : FormatValue(prop.GetValue(entity), field);
    }

    public static string? FormatValue(object? value, PdsField field) => value switch
    {
        null => null,
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal m when field.Type == PdsFieldType.Money => m.ToString("#,##0.00", CultureInfo.InvariantCulture),
        decimal m => m.ToString("0.##", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        int i => i.ToString(CultureInfo.InvariantCulture),
        string s => s,
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    /// <summary>Read-only text as it prints on CS Form 212: dd/mm/yyyy dates, option labels, N/A for blanks.</summary>
    public static string Display(string? formValue, PdsField field, IReadOnlyDictionary<int, string>? countries = null)
    {
        if (string.IsNullOrWhiteSpace(formValue))
        {
            return field.Blank;
        }

        switch (field.Type)
        {
            case PdsFieldType.Date:
                return DateOnly.TryParseExact(formValue, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                    ? ExportFormat.Date(d)
                    : formValue;
            case PdsFieldType.YesNo:
                return formValue == "true" ? "Yes" : formValue == "false" ? "No" : formValue;
            case PdsFieldType.Select:
                return field.Options?.FirstOrDefault(o => o.Value == formValue)?.Label ?? formValue;
            case PdsFieldType.Country:
                return int.TryParse(formValue, out var id) && countries?.TryGetValue(id, out var name) == true ? name : formValue;
            default:
                return formValue;
        }
    }

    // ------------------------------------------------------------------ form → entity

    /// <summary>True when every schema field of the posted row is blank (blank rows are ignored, not errors).</summary>
    public static bool IsBlank(IReadOnlyDictionary<string, string?> row, IEnumerable<PdsField> fields) =>
        fields.All(f => string.IsNullOrWhiteSpace(row.TryGetValue(f.Name, out var v) ? v : null));

    /// <summary>
    /// Parses and validates <paramref name="values"/> into <paramref name="target"/>. Blank inputs become NULL
    /// (or "" for non-nullable strings). Errors go to <paramref name="errors"/> keyed "{keyPrefix}[{Field}]".
    /// </summary>
    public static void Apply(
        object target,
        IEnumerable<PdsField> fields,
        IReadOnlyDictionary<string, string?> values,
        string keyPrefix,
        List<FieldError> errors,
        ISet<int>? countryIds = null,
        bool enforceRequired = true)
    {
        foreach (var field in fields)
        {
            var key = $"{keyPrefix}[{field.Name}]";
            var prop = Prop(target.GetType(), field.Name)
                ?? throw new InvalidOperationException($"{target.GetType().Name} has no property {field.Name}.");

            var text = NameText.Clean(values.TryGetValue(field.Name, out var raw) ? raw : null);
            if (text is null)
            {
                if (field.Required && enforceRequired)
                {
                    errors.Add(new FieldError(key, $"{field.Label} is required."));
                }

                SetBlank(target, prop);
                continue;
            }

            switch (field.Type)
            {
                case PdsFieldType.Date:
                    if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                        && date.Year is >= 1900 and <= 2200)
                    {
                        prop.SetValue(target, date);
                    }
                    else
                    {
                        errors.Add(new FieldError(key, $"{field.Label} is not a valid date."));
                    }

                    break;

                case PdsFieldType.Decimal:
                case PdsFieldType.Money:
                    if (CurrencyParser.TryParse(text, out var number) && number >= 0 && number < 100_000_000m)
                    {
                        prop.SetValue(target, Math.Round(number, 2));
                    }
                    else
                    {
                        errors.Add(new FieldError(key, $"{field.Label} must be a number{(field.Type == PdsFieldType.Money ? " like 27,000.00" : "")}."));
                    }

                    break;

                case PdsFieldType.YesNo:
                    if (text is "true" or "false")
                    {
                        prop.SetValue(target, text == "true");
                    }
                    else
                    {
                        errors.Add(new FieldError(key, $"Choose Yes or No for {field.Label.TrimEnd('?').ToLowerInvariant()}."));
                    }

                    break;

                case PdsFieldType.Select:
                    var option = field.Options?.FirstOrDefault(o => o.Value == text);
                    if (option is null)
                    {
                        errors.Add(new FieldError(key, $"Choose a valid {field.Label.ToLowerInvariant()}."));
                    }
                    else if (IsIntProperty(prop))
                    {
                        prop.SetValue(target, int.Parse(option.Value, CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        prop.SetValue(target, option.Value);
                    }

                    break;

                case PdsFieldType.Country:
                    if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var countryId)
                        && (countryIds is null || countryIds.Contains(countryId)))
                    {
                        prop.SetValue(target, countryId);
                    }
                    else
                    {
                        errors.Add(new FieldError(key, $"Choose a country from the list."));
                    }

                    break;

                default: // Text, Psgc (place names), School (school name)
                    if (text.Length > field.MaxLength)
                    {
                        errors.Add(new FieldError(key, $"{field.Label} can have at most {field.MaxLength} characters."));
                        break;
                    }

                    prop.SetValue(target, field.Upper ? text.ToUpperInvariant() : text);
                    break;
            }
        }
    }

    /// <summary>Copies the schema fields (only) from one entity to another of the same type.</summary>
    public static void Copy(object from, object to, IEnumerable<string> propertyNames)
    {
        foreach (var name in propertyNames)
        {
            var prop = Prop(from.GetType(), name)!;
            prop.SetValue(to, prop.GetValue(from));
        }
    }

    private static bool IsIntProperty(PropertyInfo prop) =>
        (Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType) == typeof(int);

    private static void SetBlank(object target, PropertyInfo prop)
    {
        var type = prop.PropertyType;
        if (type == typeof(string))
        {
            prop.SetValue(target, IsNullableString(prop) ? null : string.Empty);
        }
        else if (!type.IsValueType || Nullable.GetUnderlyingType(type) is not null)
        {
            prop.SetValue(target, null);
        }
        else
        {
            // Required value types (e.g. DateFrom, Sex) keep their current value; the Required error explains why.
        }
    }

    private static bool IsNullableString(PropertyInfo prop) =>
        NullableStrings.GetOrAdd(prop, p => new NullabilityInfoContext().Create(p).WriteState != NullabilityState.NotNull);
}