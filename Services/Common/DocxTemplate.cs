using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Erms.Services.Common;

/// <summary>How much of a "____" blank stays drawn around the value written into it.</summary>
public enum BlankLine
{
    /// <summary>The value replaces the whole line.</summary>
    None,

    /// <summary>The rest of the line follows the value (left-aligned blanks).</summary>
    End,

    /// <summary>The value sits in the middle of the line (centred blanks).</summary>
    Both,
}

/// <summary>
/// Fills a Word (.docx) template in place: find paragraphs and tables by their text, write cell values with the
/// cell's own formatting, fill "______" blanks, tick Wingdings check boxes and add table rows. Everything else in
/// the file is copied unchanged. BCL only (zip + XML), like <see cref="XlsxTemplate"/>.
/// </summary>
public sealed class DocxTemplate
{
    public static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>Wingdings: ❑ empty box and ☑ ticked box.</summary>
    public const string BoxEmpty = "F071";
    public const string BoxTicked = "F0FE";

    // Schema order of run and paragraph properties (Word refuses files with properties out of order).
    private static readonly string[] RunOrder =
    [
        "rStyle", "rFonts", "b", "bCs", "i", "iCs", "caps", "smallCaps", "strike", "dstrike", "outline", "shadow", "emboss", "imprint",
        "noProof", "snapToGrid", "vanish", "webHidden", "color", "spacing", "w", "kern", "position", "sz", "szCs", "highlight", "u",
        "effect", "bdr", "shd", "fitText", "vertAlign", "rtl", "cs", "em", "lang", "eastAsianLayout", "specVanish", "oMath",
    ];

    private static readonly string[] ParagraphOrder =
    [
        "pStyle", "keepNext", "keepLines", "pageBreakBefore", "framePr", "widowControl", "numPr", "suppressLineNumbers", "pBdr", "shd",
        "tabs", "suppressAutoHyphens", "kinsoku", "wordWrap", "overflowPunct", "topLinePunct", "autoSpaceDE", "autoSpaceDN", "bidi",
        "adjustRightInd", "snapToGrid", "spacing", "ind", "contextualSpacing", "mirrorIndents", "suppressOverlap", "jc", "textDirection",
        "textAlignment", "textboxTightWrap", "outlineLvl", "divId", "cnfStyle", "rPr", "sectPr", "pPrChange",
    ];

    private readonly Dictionary<string, byte[]> _parts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, XDocument> _xml = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];

    public DocxTemplate(byte[] docx)
    {
        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            _parts[entry.FullName] = copy.ToArray();
            _order.Add(entry.FullName);
        }
    }

    public XElement Body => Part("word/document.xml").Root!.Element(W + "body")!;

    /// <summary>An XML part, loaded once and written back by <see cref="Save"/>.</summary>
    public XDocument Part(string path)
    {
        if (!_xml.TryGetValue(path, out var doc))
        {
            doc = XDocument.Load(new MemoryStream(_parts[path]), LoadOptions.PreserveWhitespace);
            _xml[path] = doc;
        }

        return doc;
    }

    public bool HasPart(string path) => _parts.ContainsKey(path);

    public byte[] Save()
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in _order)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var stream = entry.Open();
                if (_xml.TryGetValue(name, out var doc))
                {
                    using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                    doc.Save(writer, SaveOptions.DisableFormatting);
                }
                else
                {
                    stream.Write(_parts[name]);
                }
            }
        }

        return output.ToArray();
    }

    // ------------------------------------------------------------------ finding things

    /// <summary>All text of an element (tabs as \t).</summary>
    public static string Text(XElement element)
    {
        var sb = new StringBuilder();
        foreach (var e in element.Descendants())
        {
            if (e.Name == W + "t") sb.Append(e.Value);
            else if (e.Name == W + "tab" && e.Parent?.Name == W + "r") sb.Append('\t');
        }

        return sb.ToString();
    }

    /// <summary>The first top-level table whose text contains every one of <paramref name="words"/>.</summary>
    public XElement Table(params string[] words) =>
        Body.Elements(W + "tbl").FirstOrDefault(t => Contains(Text(t), words))
        ?? throw new InvalidOperationException($"Template table not found: {string.Join(", ", words)}");

    /// <summary>The first top-level paragraph whose text contains every one of <paramref name="words"/>.</summary>
    public XElement Paragraph(params string[] words) =>
        Body.Elements(W + "p").FirstOrDefault(p => Contains(Text(p), words))
        ?? throw new InvalidOperationException($"Template paragraph not found: {string.Join(", ", words)}");

    private static bool Contains(string text, string[] words) => words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    public static List<XElement> Rows(XElement table) => [.. table.Elements(W + "tr")];

    public static List<XElement> Cells(XElement row) => [.. row.Elements(W + "tc")];

    // ------------------------------------------------------------------ writing

    /// <summary>
    /// Replaces a cell's content with <paramref name="text"/> (lines split on \n), using the formatting of the
    /// cell's first paragraph mark. Optional bold, alignment ("left", "center", "right") and size in points.
    /// </summary>
    public static void SetCell(XElement cell, string? text, bool? bold = null, string? align = null, double? size = null)
    {
        var paragraphs = cell.Elements(W + "p").ToList();
        var p = paragraphs.FirstOrDefault();
        if (p is null)
        {
            p = new XElement(W + "p");
            cell.Add(p);
        }

        foreach (var extra in paragraphs.Skip(1)) extra.Remove();

        var rPr = RunPropertiesOf(p);
        p.Elements().Where(e => e.Name != W + "pPr").Remove();

        if (align is not null)
        {
            var pPr = p.Element(W + "pPr");
            if (pPr is null)
            {
                pPr = new XElement(W + "pPr");
                p.AddFirst(pPr);
            }

            Put(pPr, new XElement(W + "jc", new XAttribute(W + "val", align is "right" or "center" ? align : "left")), ParagraphOrder);
        }

        if (bold == true) Put(rPr, new XElement(W + "b"), RunOrder);
        if (bold == false)
        {
            rPr.Elements(W + "b").Remove();
            rPr.Elements(W + "bCs").Remove();
        }

        if (size is double points)
        {
            var half = ((int)Math.Round(points * 2)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            Put(rPr, new XElement(W + "sz", new XAttribute(W + "val", half)), RunOrder);
            Put(rPr, new XElement(W + "szCs", new XAttribute(W + "val", half)), RunOrder);
            rPr.Elements(W + "spacing").Remove(); // condensed label spacing is not for values
        }

        if (string.IsNullOrEmpty(text)) return;
        var lines = text.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var run = new XElement(W + "r", new XElement(rPr));
            if (i > 0) run.Add(new XElement(W + "br"));
            run.Add(TextElement(lines[i]));
            p.Add(run);
        }
    }

    /// <summary>
    /// Fills a "___" blank inside <paramref name="scope"/> (a paragraph or cell) with <paramref name="value"/>,
    /// underlined like the line it replaces; text before and after the blank is kept. <paramref name="occurrence"/>
    /// picks the blank (0 = first still unfilled). <paramref name="keepLine"/> leaves the rest of the line drawn
    /// after the value (left-aligned blanks) or on both sides (centred blanks). Returns false if there is no such blank.
    /// </summary>
    public static bool FillBlank(XElement scope, string value, bool underline = true, int occurrence = 0, BlankLine keepLine = BlankLine.None)
    {
        var seen = 0;
        foreach (var t in scope.Descendants(W + "t").ToList())
        {
            var text = t.Value;
            var start = -1;
            var from = 0;
            while (true)
            {
                var found = text.IndexOf("___", from, StringComparison.Ordinal);
                if (found < 0) break;
                if (seen++ == occurrence)
                {
                    start = found;
                    break;
                }

                from = found;
                while (from < text.Length && text[from] == '_') from++;
            }

            if (start < 0) continue;
            var end = start;
            while (end < text.Length && text[end] == '_') end++;

            var run = t.Parent!;
            var rPr = run.Element(W + "rPr");
            XElement Props(bool? withUnderline)
            {
                var props = rPr is null ? new XElement(W + "rPr") : new XElement(rPr);
                if (withUnderline is null) return props;
                props.Elements(W + "u").Remove();
                if (withUnderline == true) Put(props, new XElement(W + "u", new XAttribute(W + "val", "single")), RunOrder);
                return props;
            }

            // Whatever followed the blank inside this run (e.g. a tab) moves after the value.
            var tail = t.ElementsAfterSelf().ToList();
            foreach (var e in tail) e.Remove();
            var before = text[..start];
            var after = text[end..];

            // A letter is about 1.5 underscores wide, so this keeps the line about as long as the printed blank.
            var leftover = keepLine == BlankLine.None ? 0 : Math.Max(0, end - start - (int)Math.Ceiling(value.Length * 1.5));
            if (keepLine == BlankLine.Both)
            {
                before += new string('_', leftover / 2);
                after = new string('_', leftover - leftover / 2) + after;
            }
            else if (keepLine == BlankLine.End)
            {
                after = new string('_', leftover) + after;
            }

            if (before.Length > 0)
            {
                t.Value = before;
                t.SetAttributeValue(XNamespace.Xml + "space", "preserve");
            }
            else
            {
                t.Remove();
            }

            var valueRun = new XElement(W + "r", Props(underline), TextElement(value));
            run.AddAfterSelf(valueRun);
            if (after.Length > 0 || tail.Count > 0)
            {
                var afterRun = new XElement(W + "r", Props(null));
                if (after.Length > 0) afterRun.Add(TextElement(after));
                afterRun.Add(tail);
                valueRun.AddAfterSelf(afterRun);
            }

            if (!run.Elements().Any(e => e.Name != W + "rPr")) run.Remove();
            return true;
        }

        return false;
    }

    /// <summary>Ticks (or clears) the <paramref name="index"/>-th Wingdings box in a paragraph (0-based).</summary>
    public static void Tick(XElement paragraph, int index, bool ticked = true)
    {
        var boxes = paragraph.Descendants(W + "sym")
            .Where(s => (string?)s.Attribute(W + "char") is BoxEmpty or BoxTicked)
            .ToList();
        if (index < boxes.Count)
        {
            boxes[index].SetAttributeValue(W + "char", ticked ? BoxTicked : BoxEmpty);
        }
    }

    /// <summary>
    /// Writes <paramref name="items"/> into a table's data rows, copying the last data row when there are more
    /// items than rows. <paramref name="cells"/> gives each row's cell texts; <paramref name="align"/> maps a column
    /// to "left", "center" or "right"; <paramref name="size"/> is the value font size in points.
    /// </summary>
    public static void FillRows<T>(List<XElement> dataRows, IReadOnlyList<T> items, Func<T, string?[]> cells,
        IReadOnlyDictionary<int, string>? align = null, double? size = null)
    {
        if (dataRows.Count == 0) return;
        while (dataRows.Count < items.Count)
        {
            var copy = Copy(dataRows[^1]);
            dataRows[^1].AddAfterSelf(copy);
            dataRows.Add(copy);
        }

        for (var i = 0; i < items.Count; i++)
        {
            var values = cells(items[i]);
            var rowCells = Cells(dataRows[i]);
            for (var c = 0; c < values.Length && c < rowCells.Count; c++)
            {
                SetCell(rowCells[c], values[c], bold: false, align: align?.GetValueOrDefault(c), size: size);
            }
        }
    }

    /// <summary>A copy of a row or paragraph without Word's per-paragraph ids (they must stay unique).</summary>
    public static XElement Copy(XElement element)
    {
        var copy = new XElement(element);
        foreach (var e in copy.DescendantsAndSelf())
        {
            e.Attributes().Where(a => a.Name.LocalName is "paraId" or "textId" && a.Name.Namespace != W).Remove();
        }

        return copy;
    }

    /// <summary>A complex field (e.g. NUMPAGES) as runs, with <paramref name="placeholder"/> shown until Word updates it.</summary>
    public static IEnumerable<XElement> Field(string instruction, string placeholder, XElement? rPr = null)
    {
        XElement Run(params object[] content) => new(W + "r", rPr is null ? null : new XElement(rPr), content);
        yield return Run(new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "begin")));
        yield return Run(new XElement(W + "instrText", new XAttribute(XNamespace.Xml + "space", "preserve"), $" {instruction} "));
        yield return Run(new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "separate")));
        yield return Run(TextElement(placeholder));
        yield return Run(new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "end")));
    }

    /// <summary>Formatting of a paragraph's text: its mark's run properties, else the first run's.</summary>
    private static XElement RunPropertiesOf(XElement p)
    {
        var mark = p.Element(W + "pPr")?.Element(W + "rPr") ?? p.Elements(W + "r").FirstOrDefault()?.Element(W + "rPr");
        return mark is null
            ? new XElement(W + "rPr")
            : new XElement(W + "rPr", mark.Elements().Where(e => e.Name.LocalName is not ("ins" or "del" or "moveFrom" or "moveTo" or "rPrChange")));
    }

    /// <summary>Adds or replaces a property element at its schema position.</summary>
    private static void Put(XElement properties, XElement child, string[] order)
    {
        properties.Elements(child.Name).Remove();
        var rank = Array.IndexOf(order, child.Name.LocalName);
        var next = properties.Elements().FirstOrDefault(e => Array.IndexOf(order, e.Name.LocalName) > rank);
        if (next is null) properties.Add(child);
        else next.AddBeforeSelf(child);
    }

    private static XElement TextElement(string text) =>
        new(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), text);
}
