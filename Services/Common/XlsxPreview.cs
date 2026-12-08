using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Erms.Services.Common;

/// <summary>One printed page of a workbook preview. Sizes are CSS pixels at 96 dpi.</summary>
/// <param name="PaperWidth">Paper width (e.g. 794 for A4).</param>
/// <param name="OffsetX">Where the content starts on the paper (left margin, plus centring).</param>
/// <param name="Scale">Print scale applied to the content (pageSetup scale or fit-to-page).</param>
/// <param name="Html">The content, absolutely positioned inside a ContentWidth × ContentHeight box.</param>
public sealed record XlsxPreviewPage(
    string Sheet, double PaperWidth, double PaperHeight, double OffsetX, double OffsetY,
    double Scale, double ContentWidth, double ContentHeight, string Html);

public sealed record XlsxPreviewMedia(byte[] Content, string ContentType);

/// <param name="Css">Font classes shared by all pages (put it in a &lt;style&gt; once).</param>
/// <param name="Media">Pictures by key; the page HTML points at them through the mediaUrl callback.</param>
public sealed record XlsxPreviewResult(IReadOnlyList<XlsxPreviewPage> Pages, string Css, IReadOnlyDictionary<string, XlsxPreviewMedia> Media);

/// <summary>
/// Draws the printable pages of an .xlsx as positioned HTML, the way Excel prints them: print areas, paper size,
/// margins and scale, column widths and row heights, merged cells, fills, borders, fonts and rich text, number and
/// date formats, text overflow into empty neighbours, pictures, text boxes, lines and form controls (check boxes,
/// drop-downs). Hidden sheets, rows and columns are skipped. Uses only the BCL (zip + XML), like <see cref="XlsxTemplate"/>.
/// </summary>
public sealed partial class XlsxPreview
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Pr = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly XNamespace X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";

    private const string RelDrawing = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing";
    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private const string RelCtrlProp = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/ctrlProp";
    private const double EmuPerPx = 9525;
    private const double PxPerPt = 96.0 / 72;
    private const int MaxDigitWidth = 7; // Calibri 11 / Arial 10 at 96 dpi

    private readonly Dictionary<string, byte[]> _parts = new(StringComparer.Ordinal);
    private readonly Func<string, string> _mediaUrl;
    private readonly Dictionary<string, XlsxPreviewMedia> _media = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _fontClasses = new(StringComparer.Ordinal);
    private readonly StringBuilder _css = new();

    private readonly List<XElement> _sst = [];
    private readonly List<Font> _fonts = [];
    private readonly List<string?> _fills = [];
    private readonly List<Borders> _borders = [];
    private readonly List<Xf> _xfs = [];
    private readonly Dictionary<int, string> _numFmts = [];
    private readonly string[] _theme = new string[12];
    private readonly string[] _indexed = (string[])DefaultIndexed.Clone();
    private string _minorFont = "Calibri";
    private string _majorFont = "Calibri Light";

    private readonly List<(string Name, string Path, string? State)> _sheets = [];
    private readonly List<(string Name, int? LocalSheet, string Value)> _names = [];

    private XlsxPreview(byte[] xlsx, Func<string, string> mediaUrl)
    {
        _mediaUrl = mediaUrl;
        using var zip = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            _parts[entry.FullName] = copy.ToArray();
        }
    }

    /// <summary>Renders every visible sheet's printable pages, in workbook order.</summary>
    /// <param name="mediaUrl">Turns a picture key into the URL the browser should load it from.</param>
    public static XlsxPreviewResult Render(byte[] xlsx, Func<string, string> mediaUrl)
    {
        var preview = new XlsxPreview(xlsx, mediaUrl);
        preview.LoadWorkbook();
        var pages = new List<XlsxPreviewPage>();
        for (var i = 0; i < preview._sheets.Count; i++)
        {
            var (name, path, state) = preview._sheets[i];
            if (state is "hidden" or "veryHidden")
            {
                continue;
            }

            pages.AddRange(new SheetRenderer(preview, i, name, path).Pages());
        }

        return new XlsxPreviewResult(pages, preview._css.ToString(), preview._media);
    }

    // ================================================================== workbook-level parts

    private void LoadWorkbook()
    {
        var workbook = Xml("xl/workbook.xml")!;
        var rels = Xml("xl/_rels/workbook.xml.rels");
        foreach (var sheet in workbook.Root!.Element(S + "sheets")?.Elements(S + "sheet") ?? [])
        {
            var id = (string?)sheet.Attribute(R + "id");
            var target = rels?.Root!.Elements(Pr + "Relationship").FirstOrDefault(r => (string?)r.Attribute("Id") == id)?.Attribute("Target")?.Value;
            if (target is not null)
            {
                _sheets.Add(((string)sheet.Attribute("name")!, Resolve("xl/workbook.xml", target), (string?)sheet.Attribute("state")));
            }
        }

        foreach (var dn in workbook.Root.Element(S + "definedNames")?.Elements(S + "definedName") ?? [])
        {
            _names.Add(((string)dn.Attribute("name")!, (int?)dn.Attribute("localSheetId"), dn.Value));
        }

        if (Xml("xl/sharedStrings.xml") is { } sst)
        {
            _sst.AddRange(sst.Root!.Elements(S + "si"));
        }

        LoadTheme();
        LoadStyles();
    }

    private void LoadTheme()
    {
        string[] fallback = ["FFFFFF", "000000", "E7E6E6", "44546A", "4472C4", "ED7D31", "A5A5A5", "FFC000", "5B9BD5", "70AD47", "0563C1", "954F72"];
        for (var i = 0; i < 12; i++) _theme[i] = "#" + fallback[i];

        var theme = Xml("xl/theme/theme1.xml");
        var scheme = theme?.Root?.Descendants(A + "clrScheme").FirstOrDefault();
        if (scheme is not null)
        {
            // Excel's theme index order swaps the first two pairs: lt1, dk1, lt2, dk2, accent1..6, hlink, folHlink.
            string[] order = ["lt1", "dk1", "lt2", "dk2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];
            for (var i = 0; i < order.Length; i++)
            {
                var el = scheme.Element(A + order[i]);
                var hex = (string?)el?.Element(A + "srgbClr")?.Attribute("val") ?? (string?)el?.Element(A + "sysClr")?.Attribute("lastClr");
                if (hex is { Length: 6 }) _theme[i] = "#" + hex;
            }
        }

        var fonts = theme?.Root?.Descendants(A + "fontScheme").FirstOrDefault();
        _minorFont = (string?)fonts?.Element(A + "minorFont")?.Element(A + "latin")?.Attribute("typeface") ?? _minorFont;
        _majorFont = (string?)fonts?.Element(A + "majorFont")?.Element(A + "latin")?.Attribute("typeface") ?? _majorFont;
    }

    private void LoadStyles()
    {
        var styles = Xml("xl/styles.xml")?.Root;
        if (styles is null)
        {
            _fonts.Add(new Font("Calibri", 11, false, false, null, false, "#000000", null));
            _fills.Add(null);
            _borders.Add(new Borders(null, null, null, null));
            _xfs.Add(new Xf(0, 0, 0, 0, null, null, false, false, 0));
            return;
        }

        var custom = styles.Element(S + "colors")?.Element(S + "indexedColors")?.Elements(S + "rgbColor").ToList();
        if (custom is { Count: > 0 })
        {
            for (var i = 0; i < custom.Count && i < _indexed.Length; i++)
            {
                if ((string?)custom[i].Attribute("rgb") is { Length: 8 } argb) _indexed[i] = "#" + argb[2..];
            }
        }

        foreach (var nf in styles.Element(S + "numFmts")?.Elements(S + "numFmt") ?? [])
        {
            _numFmts[(int)nf.Attribute("numFmtId")!] = (string)nf.Attribute("formatCode")!;
        }

        foreach (var f in styles.Element(S + "fonts")?.Elements(S + "font") ?? [])
        {
            _fonts.Add(ReadFont(f, null));
        }

        if (_fonts.Count == 0) _fonts.Add(new Font("Calibri", 11, false, false, null, false, "#000000", null));

        foreach (var fill in styles.Element(S + "fills")?.Elements(S + "fill") ?? [])
        {
            var pattern = fill.Element(S + "patternFill");
            var type = (string?)pattern?.Attribute("patternType") ?? "none";
            string? color = null;
            if (type != "none")
            {
                color = Color(pattern!.Element(S + "fgColor")) ?? Color(pattern.Element(S + "bgColor"));
                if (type != "solid" && color is null) color = "#d9d9d9";
                if (type == "gray125" && pattern.Element(S + "fgColor") is null) color = null; // Excel's reserved default fill
            }
            else if (fill.Element(S + "gradientFill") is { } gradient)
            {
                color = Color(gradient.Descendants(S + "color").FirstOrDefault());
            }

            _fills.Add(color);
        }

        foreach (var b in styles.Element(S + "borders")?.Elements(S + "border") ?? [])
        {
            _borders.Add(new Borders(Line(b.Element(S + "left")), Line(b.Element(S + "right")), Line(b.Element(S + "top")), Line(b.Element(S + "bottom"))));
        }

        foreach (var xf in styles.Element(S + "cellXfs")?.Elements(S + "xf") ?? [])
        {
            var al = xf.Element(S + "alignment");
            _xfs.Add(new Xf(
                (int?)xf.Attribute("numFmtId") ?? 0,
                (int?)xf.Attribute("fontId") ?? 0,
                (int?)xf.Attribute("fillId") ?? 0,
                (int?)xf.Attribute("borderId") ?? 0,
                (string?)al?.Attribute("horizontal"),
                (string?)al?.Attribute("vertical"),
                Flag(al?.Attribute("wrapText")),
                Flag(al?.Attribute("shrinkToFit")),
                (int?)al?.Attribute("indent") ?? 0));
        }

        if (_xfs.Count == 0) _xfs.Add(new Xf(0, 0, 0, 0, null, null, false, false, 0));
        if (_fills.Count == 0) _fills.Add(null);
        if (_borders.Count == 0) _borders.Add(new Borders(null, null, null, null));

        BorderLine? Line(XElement? side)
        {
            var style = (string?)side?.Attribute("style");
            return style is null or "none" ? null : new BorderLine(style, Color(side!.Element(S + "color")) ?? "#000000");
        }
    }

    /// <summary>A font from styles.xml (&lt;font&gt;) or a rich-text run (&lt;rPr&gt;), on top of <paramref name="baseFont"/>.</summary>
    private Font ReadFont(XElement f, Font? baseFont)
    {
        var name = (string?)f.Element(S + "name")?.Attribute("val") ?? (string?)f.Element(S + "rFont")?.Attribute("val");
        if ((string?)f.Element(S + "scheme")?.Attribute("val") == "minor" && name is null) name = _minorFont;
        if ((string?)f.Element(S + "scheme")?.Attribute("val") == "major" && name is null) name = _majorFont;

        var u = f.Element(S + "u");
        return new Font(
            name ?? baseFont?.Name ?? "Calibri",
            (double?)f.Element(S + "sz")?.Attribute("val") ?? baseFont?.Size ?? 11,
            f.Element(S + "b") is { } b ? b.Attribute("val")?.Value is not ("0" or "false") : baseFont?.Bold ?? false,
            f.Element(S + "i") is { } i ? i.Attribute("val")?.Value is not ("0" or "false") : baseFont?.Italic ?? false,
            u is null ? baseFont?.Underline : (string?)u.Attribute("val") ?? "single",
            f.Element(S + "strike") is { } st ? st.Attribute("val")?.Value is not ("0" or "false") : baseFont?.Strike ?? false,
            Color(f.Element(S + "color")) ?? baseFont?.Color ?? "#000000",
            (string?)f.Element(S + "vertAlign")?.Attribute("val") ?? baseFont?.VertAlign);
    }

    // ================================================================== colours

    private string? Color(XElement? c)
    {
        if (c is null || Flag(c.Attribute("auto")))
        {
            return null;
        }

        string? hex = null;
        if ((string?)c.Attribute("rgb") is { } argb)
        {
            hex = "#" + (argb.Length == 8 ? argb[2..] : argb);
        }
        else if ((int?)c.Attribute("theme") is { } theme && theme >= 0 && theme < _theme.Length)
        {
            hex = _theme[theme];
        }
        else if ((int?)c.Attribute("indexed") is { } indexed)
        {
            hex = indexed < _indexed.Length ? _indexed[indexed] : indexed == 65 ? "#FFFFFF" : "#000000";
        }

        if (hex is null)
        {
            return null;
        }

        var tint = (double?)c.Attribute("tint") ?? 0;
        return tint == 0 ? hex.ToLowerInvariant() : Tint(hex, tint);
    }

    /// <summary>Excel's tint: lightens (tint &gt; 0) or darkens (tint &lt; 0) the luminance in HSL.</summary>
    private static string Tint(string hex, double tint)
    {
        var (r, g, b) = Rgb(hex);
        var (h, s, l) = ToHsl(r, g, b);
        l = tint < 0 ? l * (1 + tint) : l * (1 - tint) + tint;
        var (r2, g2, b2) = FromHsl(h, s, Math.Clamp(l, 0, 1));
        return $"#{r2:x2}{g2:x2}{b2:x2}";
    }

    /// <summary>A DrawingML colour (srgbClr / schemeClr / sysClr / prstClr) with lumMod/lumOff/tint/shade.</summary>
    private string? DrawingColor(XElement? holder)
    {
        var c = holder?.Elements().FirstOrDefault(e => e.Name.LocalName is "srgbClr" or "schemeClr" or "sysClr" or "prstClr" or "scrgbClr");
        if (c is null)
        {
            return null;
        }

        var hex = c.Name.LocalName switch
        {
            "srgbClr" => "#" + (string?)c.Attribute("val"),
            "sysClr" => "#" + ((string?)c.Attribute("lastClr") ?? ((string?)c.Attribute("val") == "window" ? "FFFFFF" : "000000")),
            "prstClr" => (string?)c.Attribute("val") switch { "white" => "#FFFFFF", "black" => "#000000", "red" => "#FF0000", _ => "#000000" },
            "schemeClr" => (string?)c.Attribute("val") switch
            {
                "bg1" or "lt1" => _theme[0],
                "tx1" or "dk1" => _theme[1],
                "bg2" or "lt2" => _theme[2],
                "tx2" or "dk2" => _theme[3],
                "accent1" => _theme[4],
                "accent2" => _theme[5],
                "accent3" => _theme[6],
                "accent4" => _theme[7],
                "accent5" => _theme[8],
                "accent6" => _theme[9],
                "hlink" => _theme[10],
                "folHlink" => _theme[11],
                _ => _theme[1],
            },
            _ => "#000000",
        };

        if (hex.Length != 7)
        {
            return null;
        }

        var (r, g, b) = Rgb(hex);
        var (h, s, l) = ToHsl(r, g, b);
        foreach (var mod in c.Elements())
        {
            var v = ((double?)mod.Attribute("val") ?? 0) / 100000;
            switch (mod.Name.LocalName)
            {
                case "lumMod": l *= v; break;
                case "lumOff": l += v; break;
                case "tint": l = l * v + (1 - v); break;
                case "shade": l *= v; break;
            }
        }

        var (r2, g2, b2) = FromHsl(h, s, Math.Clamp(l, 0, 1));
        return $"#{r2:x2}{g2:x2}{b2:x2}";
    }

    private static (int R, int G, int B) Rgb(string hex) =>
        (Convert.ToInt32(hex[1..3], 16), Convert.ToInt32(hex[3..5], 16), Convert.ToInt32(hex[5..7], 16));

    private static (double H, double S, double L) ToHsl(int r, int g, int b)
    {
        double rd = r / 255.0, gd = g / 255.0, bd = b / 255.0;
        double max = Math.Max(rd, Math.Max(gd, bd)), min = Math.Min(rd, Math.Min(gd, bd));
        double h = 0, s = 0, l = (max + min) / 2;
        if (max != min)
        {
            var d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == rd ? (gd - bd) / d + (gd < bd ? 6 : 0) : max == gd ? (bd - rd) / d + 2 : (rd - gd) / d + 4;
            h /= 6;
        }

        return (h, s, l);
    }

    private static (int R, int G, int B) FromHsl(double h, double s, double l)
    {
        if (s == 0)
        {
            var v = (int)Math.Round(l * 255);
            return (v, v, v);
        }

        var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;
        return ((int)Math.Round(Hue(p, q, h + 1.0 / 3) * 255), (int)Math.Round(Hue(p, q, h) * 255), (int)Math.Round(Hue(p, q, h - 1.0 / 3) * 255));

        static double Hue(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
        }
    }

    // ================================================================== fonts → CSS classes

    private string FontClass(Font f)
    {
        var family = FontFamily(f.Name);
        var decoration = (f.Underline is not null ? f.Underline.StartsWith("double", StringComparison.Ordinal) ? "underline double" : "underline" : "")
            + (f.Strike ? " line-through" : "");
        var css = $"font-family:{family};font-size:{Num(f.Size * PxPerPt * (f.VertAlign is "superscript" or "subscript" ? 0.7 : 1))}px;"
            + (f.Bold ? "font-weight:700;" : "") + (f.Italic ? "font-style:italic;" : "")
            + (decoration.Length > 0 ? $"text-decoration:{decoration.Trim()};" : "")
            + (f.VertAlign == "superscript" ? "vertical-align:super;" : f.VertAlign == "subscript" ? "vertical-align:sub;" : "")
            + (f.Color != "#000000" ? $"color:{f.Color};" : "");

        if (!_fontClasses.TryGetValue(css, out var name))
        {
            name = $"xpf{_fontClasses.Count}";
            _fontClasses[css] = name;
            _css.Append('.').Append(name).Append('{').Append(css).Append("}\n");
        }

        return name;
    }

    private static string FontFamily(string name)
    {
        var clean = name.Replace("(Body)", "", StringComparison.Ordinal).Replace("(Headings)", "", StringComparison.Ordinal).Replace("'", "", StringComparison.Ordinal).Trim();
        var fallback = clean.Contains("Narrow", StringComparison.OrdinalIgnoreCase)
            ? "'Arial Narrow','Liberation Sans Narrow','Roboto Condensed','Helvetica Neue',Arial,sans-serif"
            : clean.StartsWith("Times", StringComparison.OrdinalIgnoreCase) ? "'Times New Roman',Times,serif"
            : clean.StartsWith("Courier", StringComparison.OrdinalIgnoreCase) ? "'Courier New',monospace"
            : "Arial,'Liberation Sans',Arimo,Helvetica,sans-serif";
        return $"'{clean}',{fallback}";
    }

    // ================================================================== media

    private string? MediaUrl(string partPath)
    {
        if (!_parts.TryGetValue(partPath, out var bytes))
        {
            return null;
        }

        var key = Convert.ToHexString(SHA256.HashData(bytes))[..20].ToLowerInvariant();
        if (!_media.ContainsKey(key))
        {
            var ext = Path.GetExtension(partPath).ToLowerInvariant();
            var type = ext switch
            {
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".gif" => "image/gif",
                ".bmp" => "image/bmp",
                ".svg" => "image/svg+xml",
                ".webp" => "image/webp",
                _ => null,
            };
            if (type is null)
            {
                return null; // EMF/WMF etc. cannot be shown by a browser
            }

            _media[key] = new XlsxPreviewMedia(bytes, type);
        }

        return _mediaUrl(key);
    }

    // ================================================================== parts

    private XDocument? Xml(string path)
    {
        if (!_parts.TryGetValue(path, out var bytes))
        {
            return null;
        }

        try
        {
            return XDocument.Load(new MemoryStream(bytes), LoadOptions.PreserveWhitespace);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    private IEnumerable<(string Id, string Type, string Path)> Rels(string partPath)
    {
        var slash = partPath.LastIndexOf('/');
        var rels = Xml($"{partPath[..(slash + 1)]}_rels/{partPath[(slash + 1)..]}.rels");
        if (rels is null)
        {
            yield break;
        }

        foreach (var r in rels.Root!.Elements(Pr + "Relationship"))
        {
            if ((string?)r.Attribute("TargetMode") == "External") continue;
            yield return ((string)r.Attribute("Id")!, (string)r.Attribute("Type")!, Resolve(partPath, (string)r.Attribute("Target")!));
        }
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
            if (segment == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
            else if (segment != ".") parts.Add(segment);
        }

        return string.Join('/', parts);
    }

    // ================================================================== values and number formats

    /// <summary>A cell's display text; rich text comes back as runs.</summary>
    private (string Text, bool Number, List<(string Text, Font Font)>? Runs) CellValue(XElement c, Xf xf)
    {
        var type = (string?)c.Attribute("t");
        var v = c.Element(S + "v")?.Value;
        switch (type)
        {
            case "s":
                return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < _sst.Count
                    ? StringItem(_sst[i], xf) : ("", false, null);
            case "inlineStr":
                return c.Element(S + "is") is { } inline ? StringItem(inline, xf) : ("", false, null);
            case "str":
            case "e":
                return (v ?? "", false, null);
            case "b":
                return (v == "1" ? "TRUE" : v == "0" ? "FALSE" : "", false, null);
            default:
                if (v is null || !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                {
                    return (v ?? "", false, null);
                }

                return (FormatNumber(number, xf.NumFmtId), true, null);
        }
    }

    private (string Text, bool Number, List<(string Text, Font Font)>? Runs) StringItem(XElement si, Xf xf)
    {
        var runs = si.Elements(S + "r").ToList();
        if (runs.Count == 0)
        {
            return (si.Element(S + "t")?.Value ?? "", false, null);
        }

        var cellFont = _fonts[Math.Clamp(xf.FontId, 0, _fonts.Count - 1)];
        var list = runs.Select(r => (r.Element(S + "t")?.Value ?? "", r.Element(S + "rPr") is { } rPr ? ReadFont(rPr, cellFont) : cellFont)).ToList();
        return (string.Concat(list.Select(x => x.Item1)), false, list);
    }

    private string FormatNumber(double value, int numFmtId)
    {
        var code = _numFmts.TryGetValue(numFmtId, out var custom) ? custom : BuiltInFormat(numFmtId);
        if (code is null or "General" or "@")
        {
            return General(value);
        }

        var sections = SplitSections(code);
        var section = value > 0 || sections.Count == 1 ? sections[0]
            : value < 0 ? sections[1]
            : sections.Count > 2 ? sections[2] : sections[0];
        if (value < 0 && sections.Count > 1)
        {
            value = -value; // the negative section carries its own sign / brackets
        }

        if (section.Length == 0)
        {
            return ""; // ;;; hides the value
        }

        if (IsDateFormat(section))
        {
            try
            {
                return FormatDate(DateTime.FromOADate(value), section);
            }
            catch (ArgumentException)
            {
                return General(value);
            }
        }

        try
        {
            var net = NetNumberFormat(section);
            return net.Length == 0 ? General(value) : value.ToString(net, CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return General(value);
        }
    }

    private static string General(double value)
    {
        if (Math.Abs(value) >= 1e11 || (value != 0 && Math.Abs(value) < 1e-9))
        {
            return value.ToString("0.#####E+00", CultureInfo.InvariantCulture);
        }

        var digits = Math.Max(0, 10 - (int)Math.Floor(Math.Log10(Math.Max(1, Math.Abs(value)))));
        return Math.Round(value, Math.Min(digits, 10)).ToString("0.##########", CultureInfo.InvariantCulture);
    }

    private static string? BuiltInFormat(int id) => id switch
    {
        0 => "General",
        1 => "0",
        2 => "0.00",
        3 => "#,##0",
        4 => "#,##0.00",
        9 => "0%",
        10 => "0.00%",
        11 => "0.00E+00",
        14 => "mm/dd/yyyy",
        15 => "d-mmm-yy",
        16 => "d-mmm",
        17 => "mmm-yy",
        18 => "h:mm AM/PM",
        19 => "h:mm:ss AM/PM",
        20 => "h:mm",
        21 => "h:mm:ss",
        22 => "m/d/yyyy h:mm",
        37 => "#,##0 ;(#,##0)",
        38 => "#,##0 ;(#,##0)",
        39 => "#,##0.00;(#,##0.00)",
        40 => "#,##0.00;(#,##0.00)",
        45 => "mm:ss",
        46 => "[h]:mm:ss",
        47 => "mmss.0",
        48 => "##0.0E+0",
        49 => "@",
        _ => null,
    };

    private static List<string> SplitSections(string code)
    {
        var sections = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < code.Length; i++)
        {
            var ch = code[i];
            if (ch == '"') quoted = !quoted;
            if (ch == '\\' && i + 1 < code.Length) { current.Append(ch).Append(code[++i]); continue; }
            if (ch == ';' && !quoted) { sections.Add(current.ToString()); current.Clear(); continue; }
            current.Append(ch);
        }

        sections.Add(current.ToString());
        return sections;
    }

    private static bool IsDateFormat(string section)
    {
        var stripped = Quoted().Replace(Brackets().Replace(section, ""), "");
        return DateLetters().IsMatch(stripped);
    }

    private static string FormatDate(DateTime d, string section)
    {
        var s = Brackets().Replace(section, "");
        var sb = new StringBuilder();
        var ampm = s.Contains("AM/PM", StringComparison.OrdinalIgnoreCase) || s.Contains("A/P", StringComparison.OrdinalIgnoreCase);
        var lastWasHour = false;
        for (var i = 0; i < s.Length;)
        {
            var ch = s[i];
            if (ch == '"')
            {
                var end = s.IndexOf('"', i + 1);
                end = end < 0 ? s.Length : end;
                sb.Append(s, i + 1, end - i - 1);
                i = end + 1;
                continue;
            }

            if (ch == '\\' && i + 1 < s.Length) { sb.Append(s[i + 1]); i += 2; continue; }
            if (ch is '_' && i + 1 < s.Length) { sb.Append(' '); i += 2; continue; }
            if (ch is '*' && i + 1 < s.Length) { i += 2; continue; }

            if (string.Compare(s, i, "AM/PM", 0, 5, StringComparison.OrdinalIgnoreCase) == 0) { sb.Append(d.Hour < 12 ? "AM" : "PM"); i += 5; continue; }
            if (string.Compare(s, i, "A/P", 0, 3, StringComparison.OrdinalIgnoreCase) == 0) { sb.Append(d.Hour < 12 ? "A" : "P"); i += 3; continue; }

            var lower = char.ToLowerInvariant(ch);
            if (lower is 'y' or 'm' or 'd' or 'h' or 's')
            {
                var n = 1;
                while (i + n < s.Length && char.ToLowerInvariant(s[i + n]) == lower) n++;
                var rest = s[(i + n)..].TrimStart();
                switch (lower)
                {
                    case 'y': sb.Append(n <= 2 ? d.ToString("yy", CultureInfo.InvariantCulture) : d.Year.ToString("0000", CultureInfo.InvariantCulture)); break;
                    case 'd':
                        sb.Append(n switch
                        {
                            1 => d.Day.ToString(CultureInfo.InvariantCulture),
                            2 => d.Day.ToString("00", CultureInfo.InvariantCulture),
                            3 => d.ToString("ddd", CultureInfo.InvariantCulture),
                            _ => d.ToString("dddd", CultureInfo.InvariantCulture),
                        });
                        break;
                    case 'h':
                        var hour = ampm ? (d.Hour % 12 == 0 ? 12 : d.Hour % 12) : d.Hour;
                        sb.Append(n >= 2 ? hour.ToString("00", CultureInfo.InvariantCulture) : hour.ToString(CultureInfo.InvariantCulture));
                        break;
                    case 's': sb.Append(n >= 2 ? d.Second.ToString("00", CultureInfo.InvariantCulture) : d.Second.ToString(CultureInfo.InvariantCulture)); break;
                    case 'm':
                        var minutes = lastWasHour || rest.StartsWith('s') || rest.StartsWith(":s", StringComparison.Ordinal);
                        if (minutes && n <= 2)
                        {
                            sb.Append(n == 2 ? d.Minute.ToString("00", CultureInfo.InvariantCulture) : d.Minute.ToString(CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(n switch
                            {
                                1 => d.Month.ToString(CultureInfo.InvariantCulture),
                                2 => d.Month.ToString("00", CultureInfo.InvariantCulture),
                                3 => d.ToString("MMM", CultureInfo.InvariantCulture),
                                5 => d.ToString("MMMM", CultureInfo.InvariantCulture)[..1],
                                _ => d.ToString("MMMM", CultureInfo.InvariantCulture),
                            });
                        }

                        break;
                }

                lastWasHour = lower == 'h' || (lastWasHour && lower is not ('d' or 'y'));
                i += n;
                continue;
            }

            if (ch == '0' && sb.Length > 0 && sb[^1] == '.') { sb.Append((d.Millisecond / 100).ToString(CultureInfo.InvariantCulture)); i++; continue; }

            sb.Append(ch);
            i++;
        }

        return sb.ToString();
    }

    /// <summary>Excel number format section → .NET custom format (literal text, padding and colours handled).</summary>
    private static string NetNumberFormat(string section)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < section.Length; i++)
        {
            var ch = section[i];
            switch (ch)
            {
                case '"':
                    var end = section.IndexOf('"', i + 1);
                    end = end < 0 ? section.Length : end;
                    sb.Append('"').Append(section, i + 1, end - i - 1).Append('"');
                    i = end;
                    break;
                case '[':
                    var close = section.IndexOf(']', i + 1);
                    close = close < 0 ? section.Length - 1 : close;
                    var inner = section.Substring(i + 1, close - i - 1);
                    if (inner.StartsWith('$'))
                    {
                        var symbol = inner[1..].Split('-')[0];
                        if (symbol.Length > 0) sb.Append('"').Append(symbol).Append('"');
                    }

                    i = close;
                    break;
                case '_':
                    sb.Append(' ');
                    i++;
                    break;
                case '*':
                    i++;
                    break;
                case '\\':
                    if (i + 1 < section.Length) sb.Append('\\').Append(section[++i]);
                    break;
                case '?':
                    sb.Append('#');
                    break;
                case '@':
                    break;
                default:
                    sb.Append(ch);
                    break;
            }
        }

        return sb.ToString();
    }

    // ================================================================== small helpers

    private static bool Flag(XAttribute? a) => a is not null && a.Value is "1" or "true";

    private static string Num(double v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);

    private static string Enc(string text) => WebUtility.HtmlEncode(text);

    private static (int Col, int Row) CellRef(string reference)
    {
        var col = 0;
        var i = 0;
        for (; i < reference.Length && char.IsLetter(reference[i]); i++)
        {
            col = col * 26 + (char.ToUpperInvariant(reference[i]) - 'A' + 1);
        }

        return (col, int.TryParse(reference[i..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var row) ? row : 0);
    }

    /// <summary>"$A$1:$N$62" (sheet prefix and $ removed) → bounds; a single cell gives a 1×1 range.</summary>
    private static (int C1, int R1, int C2, int R2)? Range(string text)
    {
        var bang = text.LastIndexOf('!');
        var body = (bang >= 0 ? text[(bang + 1)..] : text).Replace("$", "", StringComparison.Ordinal).Trim();
        var parts = body.Split(':');
        var (c1, r1) = CellRef(parts[0]);
        var (c2, r2) = parts.Length > 1 ? CellRef(parts[1]) : (c1, r1);
        if (c1 == 0 && r1 == 0) return null;
        if (r1 == 0) { r1 = 1; r2 = 1048576; } // whole columns
        if (c1 == 0) { c1 = 1; c2 = 16384; }   // whole rows
        return (Math.Min(c1, c2), Math.Min(r1, r2), Math.Max(c1, c2), Math.Max(r1, r2));
    }

    private static readonly string[] DefaultIndexed =
    [
        "#000000", "#ffffff", "#ff0000", "#00ff00", "#0000ff", "#ffff00", "#ff00ff", "#00ffff",
        "#000000", "#ffffff", "#ff0000", "#00ff00", "#0000ff", "#ffff00", "#ff00ff", "#00ffff",
        "#800000", "#008000", "#000080", "#808000", "#800080", "#008080", "#c0c0c0", "#808080",
        "#9999ff", "#993366", "#ffffcc", "#ccffff", "#660066", "#ff8080", "#0066cc", "#ccccff",
        "#000080", "#ff00ff", "#ffff00", "#00ffff", "#800080", "#800000", "#008080", "#0000ff",
        "#00ccff", "#ccffff", "#ccffcc", "#ffff99", "#99ccff", "#ff99cc", "#cc99ff", "#ffcc99",
        "#3366ff", "#33cccc", "#99cc00", "#ffcc00", "#ff9900", "#ff6600", "#666699", "#969696",
        "#003366", "#339966", "#003300", "#333300", "#993300", "#993366", "#333399", "#333333",
        "#000000", "#ffffff",
    ];

    [GeneratedRegex("\"[^\"]*\"")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"\[[^\]]*\]")]
    private static partial Regex Brackets();

    [GeneratedRegex("[ymdhsYMDHS]")]
    private static partial Regex DateLetters();

    private sealed record Font(string Name, double Size, bool Bold, bool Italic, string? Underline, bool Strike, string Color, string? VertAlign);

    private sealed record BorderLine(string Style, string Color)
    {
        public int Weight => Style switch
        {
            "thick" => 3,
            "double" => 3,
            "medium" or "mediumDashed" or "mediumDashDot" or "mediumDashDotDot" or "slantDashDot" => 2,
            "hair" => 0,
            _ => 1,
        };

        /// <summary>CSS border shorthand for a horizontal/vertical rule.</summary>
        public string Css => Style switch
        {
            "thick" => $"3px solid {Color}",
            "double" => $"3px double {Color}",
            "medium" => $"2px solid {Color}",
            "mediumDashed" or "mediumDashDot" or "mediumDashDotDot" or "slantDashDot" => $"2px dashed {Color}",
            "dashed" or "dashDot" or "dashDotDot" => $"1px dashed {Color}",
            "dotted" => $"1px dotted {Color}",
            "hair" => $"1px solid {Color}80",
            _ => $"1px solid {Color}",
        };

        public double Width => Style switch { "thick" or "double" => 3, "medium" or "mediumDashed" or "mediumDashDot" or "mediumDashDotDot" or "slantDashDot" => 2, _ => 1 };
    }

    private sealed record Borders(BorderLine? Left, BorderLine? Right, BorderLine? Top, BorderLine? Bottom);

    private sealed record Xf(int NumFmtId, int FontId, int FillId, int BorderId, string? Horizontal, string? Vertical, bool Wrap, bool Shrink, int Indent);
}