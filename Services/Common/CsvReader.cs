using System.Text;

namespace Erms.Services.Common;

/// <summary>
/// Minimal RFC 4180 reader for admin imports. Accepts UTF-8 (with or without BOM) and falls back
/// to Windows-1252 for files saved by Excel as plain "CSV", so Ñ survives either way.
/// </summary>
public static class CsvReader
{
    static CsvReader()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static async Task<CsvTable> ReadAsync(Stream stream, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        var text = Decode(buffer.ToArray());
        return Parse(text);
    }

    public static string Decode(byte[] bytes)
    {
        var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes, offset, bytes.Length - offset);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }

    public static CsvTable Parse(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(c);
                }

                continue;
            }

            switch (c)
            {
                case '"':
                    inQuotes = true;
                    break;
                case ',':
                    row.Add(field.ToString());
                    field.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    row.Add(field.ToString());
                    field.Clear();
                    AddRow(rows, row);
                    row = [];
                    break;
                default:
                    field.Append(c);
                    break;
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            AddRow(rows, row);
        }

        if (rows.Count == 0)
        {
            return new CsvTable([], []);
        }

        return new CsvTable(rows[0].Select(h => h.Trim()).ToArray(), rows.Skip(1).ToList());
    }

    private static void AddRow(List<string[]> rows, List<string> row)
    {
        if (row.Count == 1 && string.IsNullOrWhiteSpace(row[0]))
        {
            return; // blank line
        }

        rows.Add([.. row]);
    }
}

public sealed record CsvTable(string[] Headers, IReadOnlyList<string[]> Rows)
{
    /// <summary>
    /// Finds a column by comparing headers with letters/digits only, case-insensitively,
    /// so "School ID", "SchoolId" and "school_id" all match "schoolid".
    /// </summary>
    public int FindColumn(params string[] candidates)
    {
        var normalizedHeaders = Headers.Select(Normalize).ToArray();
        foreach (var candidate in candidates.Select(Normalize))
        {
            var index = Array.IndexOf(normalizedHeaders, candidate);
            if (index >= 0)
            {
                return index;
            }
        }

        return -1;
    }

    public static string Get(string[] row, int index) =>
        index >= 0 && index < row.Length ? row[index].Trim() : string.Empty;

    private static string Normalize(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
