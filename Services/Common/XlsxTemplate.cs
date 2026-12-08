using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Erms.Services.Common;

/// <summary>
/// Fills an existing .xlsx template by editing its XML parts in place, so everything the template carries
/// (styles, merged cells, print setup, legacy form-control checkboxes and drop-downs) is kept exactly.
/// Supports: text/bool/number cells, extra merges, ticking form-control checkboxes, choosing a drop-down item,
/// placing pictures inside a cell range (aspect ratio kept, centred), editing floating text boxes, and hiding sheets.
/// </summary>
public sealed partial class XlsxTemplate
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Pr = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    private const string RelDrawing = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing";
    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private const string RelCtrlProp = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/ctrlProp";
    private const string RelVml = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing";

    private const long EmuPerPixel = 9525;

    private readonly List<string> _order = [];                          // original entry order
    private readonly Dictionary<string, byte[]> _parts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, XDocument> _xml = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _sheetPaths = new(StringComparer.Ordinal);
    private int _pictureCount;

    public XlsxTemplate(byte[] template)
    {
        using var zip = new ZipArchive(new MemoryStream(template), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            _parts[entry.FullName] = copy.ToArray();
            _order.Add(entry.FullName);
        }

        var workbook = Xml("xl/workbook.xml");
        var rels = Xml("xl/_rels/workbook.xml.rels");
        foreach (var sheet in workbook.Root!.Element(S + "sheets")!.Elements(S + "sheet"))
        {
            var id = (string)sheet.Attribute(R + "id")!;
            var target = (string)rels.Root!.Elements(Pr + "Relationship").First(r => (string?)r.Attribute("Id") == id).Attribute("Target")!;
            _sheetPaths[(string)sheet.Attribute("name")!] = Resolve("xl/workbook.xml", target);
        }
    }

    public IReadOnlyCollection<string> SheetNames => _sheetPaths.Keys;

    // ------------------------------------------------------------------ cells

    /// <summary>Writes text as an inline string; the cell keeps its template style.</summary>
    public void SetText(string sheet, string cellRef, string? text)
    {
        var cell = Cell(sheet, cellRef);
        Clear(cell);
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        cell.SetAttributeValue("t", "inlineStr");
        cell.Add(new XElement(S + "is", new XElement(S + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), XmlSafe(text))));
    }

    public void SetBool(string sheet, string cellRef, bool value)
    {
        var cell = Cell(sheet, cellRef);
        Clear(cell);
        cell.SetAttributeValue("t", "b");
        cell.Add(new XElement(S + "v", value ? "1" : "0"));
    }

    public void SetNumber(string sheet, string cellRef, decimal value)
    {
        var cell = Cell(sheet, cellRef);
        Clear(cell);
        cell.Add(new XElement(S + "v", value.ToString(CultureInfo.InvariantCulture)));
    }


    /// <summary>Writes a date as the serial number Excel stores, so the cell's own date format applies.</summary>
    public void SetDate(string sheet, string cellRef, DateOnly date) =>
        SetNumber(sheet, cellRef, (decimal)date.ToDateTime(TimeOnly.MinValue).ToOADate());

    /// <summary>Sets the printed page footer: <paramref name="left"/> and <paramref name="right"/>, either may be null.</summary>
    public void SetFooter(string sheet, string? left, string? right)
    {
        var root = Sheet(sheet).Root!;
        var header = root.Element(S + "headerFooter");
        if (header is null)
        {
            header = new XElement(S + "headerFooter");
            root.Element(S + "drawing")?.AddBeforeSelf(header);
            if (header.Parent is null) root.Add(header);
        }

        var text = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(left)) text.Append("&L").Append(XmlSafe(left));
        if (!string.IsNullOrWhiteSpace(right)) text.Append("&R").Append(XmlSafe(right));

        header.Elements(S + "oddFooter").Remove();
        if (text.Length > 0) header.Add(new XElement(S + "oddFooter", text.ToString()));
    }

    // ------------------------------------------------------------------ rows

    /// <summary>
    /// Inserts <paramref name="count"/> empty copies of row <paramref name="row"/> directly beneath it: the copies
    /// keep its styles, and everything below moves down, merges included. <paramref name="height"/> sets the copies'
    /// row height in points, which a form's first row often does not share. Drawings and form controls anchored
    /// below the insertion point are not moved, so insert above them (as the data rows of a form are).
    /// </summary>
    public void InsertRowsBelow(string sheet, int row, int count, double? height = null)
    {
        if (count <= 0)
        {
            return;
        }

        var root = Sheet(sheet).Root!;
        var data = root.Element(S + "sheetData")!;
        var source = data.Elements(S + "row").FirstOrDefault(r => (int?)r.Attribute("r") == row)
            ?? throw new ArgumentException($"Sheet '{sheet}' has no row {row} to copy.", nameof(row));

        // Move the rows below down first, so the copies land in the gap.
        foreach (var below in data.Elements(S + "row").Where(r => (int)r.Attribute("r")! > row).ToList())
        {
            Shift(below, count);
        }

        var last = source;
        for (var i = 1; i <= count; i++)
        {
            var copy = new XElement(source);
            Shift(copy, i);
            foreach (var cell in copy.Elements(S + "c"))
            {
                Clear(cell);
            }

            if (height is double points)
            {
                copy.SetAttributeValue("ht", points.ToString(CultureInfo.InvariantCulture));
                copy.SetAttributeValue("customHeight", "true");
            }

            last.AddAfterSelf(copy);
            last = copy;
        }

        foreach (var merge in root.Element(S + "mergeCells")?.Elements(S + "mergeCell") ?? [])
        {
            var text = (string)merge.Attribute("ref")!;
            var (c1, r1, c2, r2) = Range(text);
            if (r1 > row)
            {
                merge.SetAttributeValue("ref", $"{ColName(c1)}{r1 + count}:{ColName(c2)}{r2 + count}");
            }
            else if (r2 >= row)
            {
                merge.SetAttributeValue("ref", $"{ColName(c1)}{r1}:{ColName(c2)}{r2 + count}"); // spans the gap: grow it
            }
        }

        var dimension = root.Element(S + "dimension");
        if (dimension is not null)
        {
            var (c1, r1, c2, r2) = Range((string)dimension.Attribute("ref")!);
            dimension.SetAttributeValue("ref", $"{ColName(c1)}{r1}:{ColName(c2)}{Math.Max(r2 + count, row + count)}");
        }
    }

    /// <summary>Sets a row's printed height in points.</summary>
    public void SetRowHeight(string sheet, int row, double height)
    {
        var data = Sheet(sheet).Root!.Element(S + "sheetData")!;
        var rowElement = data.Elements(S + "row").FirstOrDefault(r => (int?)r.Attribute("r") == row);
        if (rowElement is null)
        {
            return;
        }

        rowElement.SetAttributeValue("ht", height.ToString(CultureInfo.InvariantCulture));
        rowElement.SetAttributeValue("customHeight", "true");
    }

    private static void Shift(XElement rowElement, int by)
    {
        var target = (int)rowElement.Attribute("r")! + by;
        rowElement.SetAttributeValue("r", target);
        foreach (var cell in rowElement.Elements(S + "c"))
        {
            var (col, _) = Ref((string)cell.Attribute("r")!);
            cell.SetAttributeValue("r", $"{ColName(col)}{target}");
        }
    }

    private static string ColName(int col)
    {
        var name = "";
        for (; col > 0; col = (col - 1) / 26)
        {
            name = (char)('A' + ((col - 1) % 26)) + name;
        }

        return name;
    }

    /// <summary>Adds a merge (e.g. "A12:D12") unless it already exists or would overlap another merge.</summary>
    public void EnsureMerge(string sheet, string range)
    {
        var merges = Sheet(sheet).Root!.Element(S + "mergeCells");
        if (merges is null)
        {
            return;
        }

        var wanted = Range(range);
        foreach (var existing in merges.Elements(S + "mergeCell"))
        {
            var other = Range((string)existing.Attribute("ref")!);
            if (wanted.C1 <= other.C2 && other.C1 <= wanted.C2 && wanted.R1 <= other.R2 && other.R1 <= wanted.R2)
            {
                return; // already merged (or overlapping): leave the template alone
            }
        }

        merges.Add(new XElement(S + "mergeCell", new XAttribute("ref", range)));
        merges.SetAttributeValue("count", merges.Elements(S + "mergeCell").Count());
    }

    // ------------------------------------------------------------------ legacy form controls

    /// <summary>Ticks/unticks the form-control checkbox linked to <paramref name="linkedCell"/> (cell, control and VML).</summary>
    public void SetCheckBox(string sheet, string linkedCell, bool value)
    {
        SetBool(sheet, linkedCell, value);
        foreach (var control in ControlParts(sheet, linkedCell))
        {
            control.Root!.SetAttributeValue("checked", value ? "Checked" : null);
        }

        EditVmlClientData(sheet, linkedCell, data =>
        {
            data = CheckedRegex().Replace(data, "");
            return value ? data.Replace("</x:ClientData>", "<x:Checked>1</x:Checked></x:ClientData>") : data;
        });
    }

    /// <summary>Selects item <paramref name="index"/> (1-based) of a form-control drop-down.</summary>
    public void SetDropDown(string sheet, string linkedCell, int index)
    {
        SetNumber(sheet, linkedCell, index);
        foreach (var control in ControlParts(sheet, linkedCell))
        {
            control.Root!.SetAttributeValue("sel", index);
        }

        EditVmlClientData(sheet, linkedCell, data =>
        {
            data = SelRegex().Replace(data, "");
            return data.Replace("</x:ClientData>", $"<x:Sel>{index}</x:Sel></x:ClientData>");
        });
    }

    public string? GetText(string sheet, string cellRef)
    {
        var (col, row) = Ref(cellRef);
        var cell = Sheet(sheet).Root!.Element(S + "sheetData")!.Elements(S + "row")
            .FirstOrDefault(r => (int?)r.Attribute("r") == row)?.Elements(S + "c")
            .FirstOrDefault(c => (string?)c.Attribute("r") == cellRef);
        if (cell is null)
        {
            return null;
        }

        var type = (string?)cell.Attribute("t");
        if (type == "inlineStr")
        {
            return string.Concat(cell.Descendants(S + "t").Select(t => t.Value));
        }

        var v = cell.Element(S + "v")?.Value;
        if (type == "s" && int.TryParse(v, out var i))
        {
            var sst = Xml("xl/sharedStrings.xml").Root!.Elements(S + "si").ElementAt(i);
            return string.Concat(sst.Descendants(S + "t").Select(t => t.Value));
        }

        return v;
    }

    // ------------------------------------------------------------------ pictures

    /// <summary>Places a PNG/JPEG centred inside <paramref name="range"/> (e.g. "K50:N55"), keeping its aspect ratio.</summary>
    public void AddPicture(string sheet, string range, byte[] image, string name, double paddingPx = 3)
    {
        var (extension, contentType, width, height) = ImageInfo(image);
        var box = Range(range);
        var sheetDoc = Sheet(sheet);

        var colWidths = Enumerable.Range(box.C1, box.C2 - box.C1 + 1).Select(c => ColumnPixels(sheetDoc, c)).ToArray();
        var rowHeights = Enumerable.Range(box.R1, box.R2 - box.R1 + 1).Select(r => RowPixels(sheetDoc, r)).ToArray();
        var boxW = colWidths.Sum() - 2 * paddingPx;
        var boxH = rowHeights.Sum() - 2 * paddingPx;
        var scale = Math.Min(boxW / width, boxH / height);
        var w = Math.Max(1, width * scale);
        var h = Math.Max(1, height * scale);

        var (col, colOff) = Walk(colWidths, paddingPx + (boxW - w) / 2);
        var (row, rowOff) = Walk(rowHeights, paddingPx + (boxH - h) / 2);

        _pictureCount++;
        var mediaPath = $"xl/media/erms_image{_pictureCount}.{extension}";
        _parts[mediaPath] = image;
        EnsureDefaultContentType(extension, contentType);

        var drawingPath = DrawingFor(sheet);
        var relId = AddRelationship(drawingPath, RelImage, $"../media/erms_image{_pictureCount}.{extension}");

        var cx = (long)Math.Round(w * EmuPerPixel);
        var cy = (long)Math.Round(h * EmuPerPixel);
        Xml(drawingPath).Root!.Add(
            new XElement(Xdr + "oneCellAnchor",
                new XElement(Xdr + "from",
                    new XElement(Xdr + "col", box.C1 - 1 + col),
                    new XElement(Xdr + "colOff", (long)Math.Round(colOff * EmuPerPixel)),
                    new XElement(Xdr + "row", box.R1 - 1 + row),
                    new XElement(Xdr + "rowOff", (long)Math.Round(rowOff * EmuPerPixel))),
                new XElement(Xdr + "ext", new XAttribute("cx", cx), new XAttribute("cy", cy)),
                new XElement(Xdr + "pic",
                    new XElement(Xdr + "nvPicPr",
                        new XElement(Xdr + "cNvPr", new XAttribute("id", 60000 + _pictureCount), new XAttribute("name", name)),
                        new XElement(Xdr + "cNvPicPr", new XElement(A + "picLocks", new XAttribute("noChangeAspect", "1")))),
                    new XElement(Xdr + "blipFill",
                        new XElement(A + "blip", new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName), new XAttribute(R + "embed", relId)),
                        new XElement(A + "stretch", new XElement(A + "fillRect"))),
                    new XElement(Xdr + "spPr",
                        new XElement(A + "xfrm",
                            new XElement(A + "off", new XAttribute("x", 0), new XAttribute("y", 0)),
                            new XElement(A + "ext", new XAttribute("cx", cx), new XAttribute("cy", cy))),
                        new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")))),
                new XElement(Xdr + "clientData")));
    }

    // ------------------------------------------------------------------ drawings

    /// <summary>
    /// Replaces the text of the first floating text box (a shape's txBody) whose current text starts with
    /// <paramref name="startsWith"/>. Each line becomes one paragraph; the original run properties (font,
    /// size, weight) are carried over, per-paragraph where a format exists. Also clears any overflow-clipping
    /// on the box so a longer line isn't rendered to nothing by non-Excel renderers.
    /// </summary>
    public bool SetDrawingText(string sheet, string startsWith, IReadOnlyList<string> lines)
    {
        var drawingPath = RelatedParts(_sheetPaths[sheet], RelDrawing).FirstOrDefault();
        if (drawingPath is null)
        {
            return false;
        }

        foreach (var shape in Xml(drawingPath).Descendants(Xdr + "sp"))
        {
            var body = shape.Element(Xdr + "txBody");
            if (body is null)
            {
                continue;
            }

            var current = string.Concat(body.Descendants(A + "t").Select(t => (string)t)).TrimStart();
            if (!current.StartsWith(startsWith, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Some of these boxes are drawn a hair shorter than the line they hold and are set to clip.
            // Excel overflows them anyway so the school never saw it, but every other renderer - our own
            // preview included - clips the line to nothing. Since the text is about to change length,
            // let it overflow and drop the vertical padding.
            if (body.Element(A + "bodyPr") is { } bodyProperties)
            {
                bodyProperties.Attribute("vertOverflow")?.Remove();
                bodyProperties.Attribute("horzOverflow")?.Remove();
                bodyProperties.SetAttributeValue("tIns", "0");
                bodyProperties.SetAttributeValue("bIns", "0");
            }

            var paragraphs = body.Elements(A + "p").ToList();

            // The run properties carry the font, size and weight; the text is all that changes.
            var formats = paragraphs
                .Select(p => p.Elements(A + "r").FirstOrDefault()?.Element(A + "rPr"))
                .Where(x => x is not null)
                .Select(x => x!)
                .ToList();

            foreach (var paragraph in paragraphs)
            {
                paragraph.Remove();
            }

            var written = lines.Count == 0 ? [string.Empty] : lines;
            for (var i = 0; i < written.Count; i++)
            {
                var format = formats.ElementAtOrDefault(i) ?? formats.LastOrDefault();
                var run = new XElement(A + "r");
                if (format is not null)
                {
                    run.Add(new XElement(format));
                }

                run.Add(new XElement(A + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), XmlSafe(written[i])));

                var paragraph = paragraphs.ElementAtOrDefault(i);
                var rebuilt = new XElement(A + "p");
                if (paragraph?.Element(A + "pPr") is { } properties)
                {
                    rebuilt.Add(new XElement(properties));
                }

                rebuilt.Add(run);
                body.Add(rebuilt);
            }

            return true;
        }

        return false;
    }

    // ------------------------------------------------------------------ sheets / workbook

    public void HideSheet(string sheet)
    {
        var element = Xml("xl/workbook.xml").Root!.Element(S + "sheets")!.Elements(S + "sheet").First(s => (string?)s.Attribute("name") == sheet);
        element.SetAttributeValue("state", "hidden");
    }

    /// <summary>
    /// Drops a sheet's print area. A hidden sheet that still declares one is exported to PDF by
    /// LibreOffice even though it is hidden, which turns a one-page form into three.
    /// </summary>
    public void RemovePrintArea(string sheet)
    {
        var names = Xml("xl/workbook.xml").Root!.Element(S + "definedNames");
        if (names is null)
        {
            return;
        }

        var index = _sheetPaths.Keys.ToList().IndexOf(sheet);
        foreach (var name in names.Elements(S + "definedName")
                     .Where(n => (string?)n.Attribute("name") == "_xlnm.Print_Area"
                                 && ((int?)n.Attribute("localSheetId") == index
                                     || (n.Value.Contains($"'{sheet}'!", StringComparison.Ordinal)
                                         || n.Value.StartsWith($"{sheet}!", StringComparison.Ordinal))))
                     .ToList())
        {
            name.Remove();
        }

        if (!names.Elements().Any())
        {
            names.Remove();
        }
    }

    /// <summary>Opens on the first sheet, scrolled to A1 (templates are often saved mid-page).</summary>
    public void ResetViews(string firstSheet)
    {
        var view = Xml("xl/workbook.xml").Root!.Element(S + "bookViews")?.Element(S + "workbookView");
        if (view is not null)
        {
            view.SetAttributeValue("activeTab", _sheetPaths.Keys.ToList().IndexOf(firstSheet));
            view.SetAttributeValue("firstSheet", null);
        }

        foreach (var name in _sheetPaths.Keys)
        {
            foreach (var sv in Sheet(name).Root!.Element(S + "sheetViews")?.Elements(S + "sheetView") ?? [])
            {
                sv.SetAttributeValue("tabSelected", name == firstSheet ? "1" : null);
                sv.SetAttributeValue("topLeftCell", null);
                foreach (var pane in sv.Elements(S + "pane").ToList()) pane.Remove();
                foreach (var selection in sv.Elements(S + "selection").ToList()) selection.Remove();
                sv.Add(new XElement(S + "selection", new XAttribute("activeCell", "A1"), new XAttribute("sqref", "A1")));
            }
        }
    }

    public byte[] Save()
    {
        foreach (var (path, doc) in _xml)
        {
            using var buffer = new MemoryStream();
            using (var writer = XmlWriter.Create(buffer, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false }))
            {
                doc.Save(writer);
            }

            _parts[path] = buffer.ToArray();
        }

        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            var names = _order.Where(_parts.ContainsKey).Concat(_parts.Keys.Except(_order)).ToList();
            foreach (var name in names)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var stream = entry.Open();
                stream.Write(_parts[name]);
            }
        }

        return output.ToArray();
    }

    // ------------------------------------------------------------------ internals

    private XDocument Sheet(string name) =>
        Xml(_sheetPaths.TryGetValue(name, out var path) ? path : throw new ArgumentException($"Template has no sheet '{name}'.", nameof(name)));

    private XDocument Xml(string path)
    {
        if (!_xml.TryGetValue(path, out var doc))
        {
            doc = _parts.TryGetValue(path, out var bytes)
                ? XDocument.Load(new MemoryStream(bytes), LoadOptions.PreserveWhitespace)
                : throw new FileNotFoundException($"Template part {path} not found.");
            _xml[path] = doc;
        }

        return doc;
    }

    private XElement Cell(string sheet, string cellRef)
    {
        var (col, row) = Ref(cellRef);
        var data = Sheet(sheet).Root!.Element(S + "sheetData")!;

        var rowEl = data.Elements(S + "row").FirstOrDefault(r => (int?)r.Attribute("r") == row);
        if (rowEl is null)
        {
            rowEl = new XElement(S + "row", new XAttribute("r", row));
            var after = data.Elements(S + "row").LastOrDefault(r => (int)r.Attribute("r")! < row);
            if (after is null) data.AddFirst(rowEl); else after.AddAfterSelf(rowEl);
        }

        var cell = rowEl.Elements(S + "c").FirstOrDefault(c => (string?)c.Attribute("r") == cellRef);
        if (cell is null)
        {
            cell = new XElement(S + "c", new XAttribute("r", cellRef));
            var before = rowEl.Elements(S + "c").LastOrDefault(c => Ref((string)c.Attribute("r")!).Col < col);
            if (before is null) rowEl.AddFirst(cell); else before.AddAfterSelf(cell);
            rowEl.SetAttributeValue("spans", null); // spans is an optional hint; drop it rather than keep a wrong one
        }

        return cell;
    }

    private static void Clear(XElement cell)
    {
        cell.SetAttributeValue("t", null);
        cell.Elements().Remove();
    }

    private IEnumerable<XDocument> ControlParts(string sheet, string linkedCell)
    {
        var sheetPath = _sheetPaths[sheet];
        foreach (var target in RelatedParts(sheetPath, RelCtrlProp))
        {
            var doc = Xml(target);
            if (string.Equals((string?)doc.Root!.Attribute("fmlaLink"), linkedCell, StringComparison.OrdinalIgnoreCase))
            {
                yield return doc;
            }
        }
    }

    /// <summary>VML is not always well-formed XML, so it is edited as text: only the shape linked to the cell changes.</summary>
    private void EditVmlClientData(string sheet, string linkedCell, Func<string, string> edit)
    {
        foreach (var path in RelatedParts(_sheetPaths[sheet], RelVml))
        {
            var text = Encoding.UTF8.GetString(_parts[path]);
            var link = text.IndexOf($"<x:FmlaLink>{linkedCell}</x:FmlaLink>", StringComparison.OrdinalIgnoreCase);
            if (link < 0)
            {
                continue;
            }

            var start = text.LastIndexOf("<x:ClientData", link, StringComparison.Ordinal);
            var end = text.IndexOf("</x:ClientData>", link, StringComparison.Ordinal) + "</x:ClientData>".Length;
            if (start < 0 || end < link)
            {
                continue;
            }

            text = text[..start] + edit(text[start..end]) + text[end..];
            _parts[path] = Encoding.UTF8.GetBytes(text);
        }
    }

    private IEnumerable<string> RelatedParts(string partPath, string type)
    {
        var relsPath = RelsPath(partPath);
        if (!_parts.ContainsKey(relsPath) && !_xml.ContainsKey(relsPath))
        {
            return [];
        }

        return Xml(relsPath).Root!.Elements(Pr + "Relationship")
            .Where(r => (string?)r.Attribute("Type") == type && (string?)r.Attribute("TargetMode") != "External")
            .Select(r => Resolve(partPath, (string)r.Attribute("Target")!))
            .ToList();
    }

    /// <summary>The sheet's drawing part; created (with its &lt;drawing&gt; element and content type) when missing.</summary>
    private string DrawingFor(string sheet)
    {
        var sheetPath = _sheetPaths[sheet];
        var existing = RelatedParts(sheetPath, RelDrawing).FirstOrDefault();
        if (existing is not null)
        {
            return existing;
        }

        var n = 1;
        while (_parts.ContainsKey($"xl/drawings/drawing{n}.xml") || _xml.ContainsKey($"xl/drawings/drawing{n}.xml")) n++;
        var path = $"xl/drawings/drawing{n}.xml";
        _xml[path] = new XDocument(new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(Xdr + "wsDr", new XAttribute(XNamespace.Xmlns + "xdr", Xdr.NamespaceName), new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName)));
        _parts[path] = [];

        var types = Xml("[Content_Types].xml").Root!;
        types.Add(new XElement(Ct + "Override", new XAttribute("PartName", "/" + path),
            new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.drawing+xml")));

        var relId = AddRelationship(sheetPath, RelDrawing, $"../drawings/drawing{n}.xml");
        var root = Sheet(sheet).Root!;
        var drawing = new XElement(S + "drawing", new XAttribute(R + "id", relId));
        string[] laterSiblings = ["legacyDrawing", "legacyDrawingHF", "drawingHF", "picture", "oleObjects", "controls", "webPublishItems", "tableParts", "extLst"];
        var next = root.Elements().FirstOrDefault(e => laterSiblings.Contains(e.Name.LocalName) || e.Name == Mc + "AlternateContent");
        if (next is null) root.Add(drawing); else next.AddBeforeSelf(drawing);
        if (root.GetNamespaceOfPrefix("r") is null) root.SetAttributeValue(XNamespace.Xmlns + "r", R.NamespaceName);
        return path;
    }

    private string AddRelationship(string partPath, string type, string target)
    {
        var relsPath = RelsPath(partPath);
        if (!_parts.ContainsKey(relsPath) && !_xml.ContainsKey(relsPath))
        {
            _xml[relsPath] = new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), new XElement(Pr + "Relationships"));
            _parts[relsPath] = [];
        }

        var root = Xml(relsPath).Root!;
        var ids = root.Elements(Pr + "Relationship").Select(r => (string?)r.Attribute("Id")).ToHashSet();
        var n = 1;
        while (ids.Contains($"rIdErms{n}")) n++;
        var id = $"rIdErms{n}";
        root.Add(new XElement(Pr + "Relationship", new XAttribute("Id", id), new XAttribute("Type", type), new XAttribute("Target", target)));
        return id;
    }

    private void EnsureDefaultContentType(string extension, string contentType)
    {
        var root = Xml("[Content_Types].xml").Root!;
        if (!root.Elements(Ct + "Default").Any(d => string.Equals((string?)d.Attribute("Extension"), extension, StringComparison.OrdinalIgnoreCase)))
        {
            root.AddFirst(new XElement(Ct + "Default", new XAttribute("Extension", extension), new XAttribute("ContentType", contentType)));
        }
    }

    private static string RelsPath(string partPath)
    {
        var slash = partPath.LastIndexOf('/');
        return $"{partPath[..(slash + 1)]}_rels/{partPath[(slash + 1)..]}.rels";
    }

    private static string Resolve(string fromPart, string target)
    {
        if (target.StartsWith('/'))
        {
            return target[1..];
        }

        var parts = fromPart.Split('/').SkipLast(1).ToList();
        foreach (var segment in target.Split('/'))
        {
            if (segment == "..") parts.RemoveAt(parts.Count - 1);
            else if (segment != ".") parts.Add(segment);
        }

        return string.Join('/', parts);
    }

    private static double ColumnPixels(XDocument sheet, int col)
    {
        var root = sheet.Root!;
        var width = root.Element(S + "cols")?.Elements(S + "col")
            .FirstOrDefault(c => (int)c.Attribute("min")! <= col && col <= (int)c.Attribute("max")!) is { } colEl
            ? (colEl.Attribute("hidden")?.Value == "1" ? 0 : (double?)colEl.Attribute("width"))
            : null;
        width ??= (double?)root.Element(S + "sheetFormatPr")?.Attribute("defaultColWidth") ?? 8.43;
        return Math.Truncate((256 * width.Value + Math.Truncate(128.0 / 7)) / 256 * 7); // Excel's width-to-pixel rule (7 px digit)
    }

    private static double RowPixels(XDocument sheet, int row)
    {
        var root = sheet.Root!;
        var rowEl = root.Element(S + "sheetData")!.Elements(S + "row").FirstOrDefault(r => (int?)r.Attribute("r") == row);
        var points = (double?)rowEl?.Attribute("ht") ?? (double?)root.Element(S + "sheetFormatPr")?.Attribute("defaultRowHeight") ?? 15;
        return rowEl?.Attribute("hidden")?.Value == "1" ? 0 : points * 96 / 72;
    }

    /// <summary>Finds the cell (index into <paramref name="sizes"/>) and offset where <paramref name="offset"/> pixels land.</summary>
    private static (int Index, double Offset) Walk(double[] sizes, double offset)
    {
        for (var i = 0; i < sizes.Length; i++)
        {
            if (offset < sizes[i] || i == sizes.Length - 1)
            {
                return (i, Math.Max(0, Math.Min(offset, sizes[i])));
            }

            offset -= sizes[i];
        }

        return (0, 0);
    }

    private static (string Extension, string ContentType, double Width, double Height) ImageInfo(byte[] b)
    {
        if (b.Length > 24 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)
        {
            return ("png", "image/png", BigEndian(b, 16), BigEndian(b, 20));
        }

        if (b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8)
        {
            var i = 2;
            while (i + 9 < b.Length)
            {
                if (b[i] != 0xFF) { i++; continue; }
                var marker = b[i + 1];
                var length = (b[i + 2] << 8) | b[i + 3];
                // SOF0..SOF15 except DHT (C4), JPG (C8) and DAC (CC) carry the frame size.
                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                {
                    return ("jpeg", "image/jpeg", (b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
                }

                i += 2 + length;
            }

            return ("jpeg", "image/jpeg", 300, 300);
        }

        throw new ArgumentException("Only PNG and JPEG pictures are supported.");

        static double BigEndian(byte[] bytes, int at) => (bytes[at] << 24) | (bytes[at + 1] << 16) | (bytes[at + 2] << 8) | bytes[at + 3];
    }

    private static (int Col, int Row) Ref(string cellRef)
    {
        var col = 0;
        var i = 0;
        for (; i < cellRef.Length && char.IsLetter(cellRef[i]); i++)
        {
            col = col * 26 + (char.ToUpperInvariant(cellRef[i]) - 'A' + 1);
        }

        return (col, int.Parse(cellRef[i..], CultureInfo.InvariantCulture));
    }

    private static (int C1, int R1, int C2, int R2) Range(string range)
    {
        var parts = range.Split(':');
        var (c1, r1) = Ref(parts[0]);
        var (c2, r2) = parts.Length > 1 ? Ref(parts[1]) : (c1, r1);
        return (c1, r1, c2, r2);
    }

    /// <summary>Removes characters XML 1.0 cannot carry.</summary>
    private static string XmlSafe(string text) =>
        text.Any(ch => ch < 0x20 && ch is not '\t' and not '\n' and not '\r')
            ? new string(text.Where(ch => ch >= 0x20 || ch is '\t' or '\n' or '\r').ToArray())
            : text;

    [GeneratedRegex(@"<x:Checked>[^<]*</x:Checked>\s*")]
    private static partial Regex CheckedRegex();

    [GeneratedRegex(@"<x:Sel>[^<]*</x:Sel>\s*")]
    private static partial Regex SelRegex();
}