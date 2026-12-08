using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Erms.Services.Common;

public sealed partial class XlsxPreview
{
    private readonly Dictionary<string, SheetRenderer> _sheetCache = new(StringComparer.Ordinal);

    /// <summary>Display text of a cell on any sheet (used by drop-down controls whose list lives elsewhere).</summary>
    private string CellText(string sheetName, int row, int col)
    {
        if (!_sheetCache.TryGetValue(sheetName, out var sheet))
        {
            var index = _sheets.FindIndex(s => string.Equals(s.Name, sheetName, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return "";
            sheet = new SheetRenderer(this, index, _sheets[index].Name, _sheets[index].Path);
        }

        return sheet.Text(row, col);
    }

    private sealed class SheetRenderer
    {
        private readonly XlsxPreview _x;
        private readonly int _index;
        private readonly string _name;
        private readonly string _path;
        private readonly XElement _root;

        private readonly Dictionary<long, XElement> _cells = [];
        private readonly SortedDictionary<int, List<(int Col, XElement Cell)>> _rowCells = [];
        private readonly Dictionary<int, XElement> _rows = [];
        private readonly List<(int Min, int Max, double? Width, bool Hidden, int? Style)> _cols = [];
        private readonly double _defaultColPx;
        private readonly double _defaultRowPx;
        private readonly List<(int C1, int R1, int C2, int R2)> _merges = [];
        private readonly Dictionary<long, int> _mergeAt = [];
        private readonly Dictionary<long, (string Text, bool Number, List<(string Text, Font Font)>? Runs)> _values = [];
        private readonly Dictionary<int, double> _colPx = [];
        private readonly Dictionary<int, double> _rowPx = [];

        private List<DrawingObject>? _drawings;
        private readonly Dictionary<string, XElement> _shapesById = new(StringComparer.Ordinal);

        public SheetRenderer(XlsxPreview x, int index, string name, string path)
        {
            _x = x;
            _index = index;
            _name = name;
            _path = path;
            _root = x.Xml(path)?.Root ?? new XElement(S + "worksheet");
            x._sheetCache[name] = this;

            var format = _root.Element(S + "sheetFormatPr");
            var defaultWidth = (double?)format?.Attribute("defaultColWidth");
            _defaultColPx = defaultWidth is { } w ? WidthToPx(w) : ((int?)format?.Attribute("baseColWidth") ?? 8) * MaxDigitWidth + 5 + 3;
            _defaultRowPx = ((double?)format?.Attribute("defaultRowHeight") ?? 15) * PxPerPt;

            foreach (var col in _root.Element(S + "cols")?.Elements(S + "col") ?? [])
            {
                _cols.Add(((int)col.Attribute("min")!, (int)col.Attribute("max")!, (double?)col.Attribute("width"), Flag(col.Attribute("hidden")), (int?)col.Attribute("style")));
            }

            foreach (var row in _root.Element(S + "sheetData")?.Elements(S + "row") ?? [])
            {
                if ((int?)row.Attribute("r") is not { } r) continue;
                _rows[r] = row;
                var list = new List<(int, XElement)>();
                var nextCol = 1;
                foreach (var c in row.Elements(S + "c"))
                {
                    var col = (string?)c.Attribute("r") is { } reference ? CellRef(reference).Col : nextCol;
                    nextCol = col + 1;
                    _cells[Key(r, col)] = c;
                    list.Add((col, c));
                }

                _rowCells[r] = list;
            }

            foreach (var m in _root.Element(S + "mergeCells")?.Elements(S + "mergeCell") ?? [])
            {
                if (Range((string)m.Attribute("ref")!) is not { } range) continue;
                var i = _merges.Count;
                _merges.Add(range);
                for (var r = range.R1; r <= range.R2; r++)
                    for (var c = range.C1; c <= range.C2; c++)
                        _mergeAt[Key(r, c)] = i;
            }
        }

        // ------------------------------------------------------------------ geometry

        private static long Key(int r, int c) => (long)r * 20000 + c;

        private static double WidthToPx(double width) => Math.Truncate((256 * width + Math.Truncate(128.0 / MaxDigitWidth)) / 256 * MaxDigitWidth);

        private double ColPx(int c)
        {
            if (_colPx.TryGetValue(c, out var px)) return px;
            var def = _cols.FirstOrDefault(d => d.Min <= c && c <= d.Max);
            px = def.Max == 0 ? _defaultColPx : def.Hidden ? 0 : def.Width is { } w ? WidthToPx(w) : _defaultColPx;
            return _colPx[c] = px;
        }

        private double RowPx(int r)
        {
            if (_rowPx.TryGetValue(r, out var px)) return px;
            px = _rows.TryGetValue(r, out var row)
                ? Flag(row.Attribute("hidden")) ? 0 : ((double?)row.Attribute("ht") is { } ht ? ht * PxPerPt : _defaultRowPx)
                : _defaultRowPx;
            return _rowPx[r] = px;
        }

        /// <summary>Left edge of 0-based column <paramref name="col0"/> (= sum of the widths before it).</summary>
        private double AbsX(int col0)
        {
            double x = 0;
            for (var c = 1; c <= col0; c++) x += ColPx(c);
            return x;
        }

        private double AbsY(int row0)
        {
            double y = 0;
            for (var r = 1; r <= row0; r++) y += RowPx(r);
            return y;
        }

        // ------------------------------------------------------------------ cells

        private Xf XfAt(int r, int c)
        {
            int? s = null;
            if (_cells.TryGetValue(Key(r, c), out var cell)) s = (int?)cell.Attribute("s");
            else if (_rows.TryGetValue(r, out var row) && Flag(row.Attribute("customFormat"))) s = (int?)row.Attribute("s");
            else s = _cols.FirstOrDefault(d => d.Min <= c && c <= d.Max).Style;
            var i = s ?? 0;
            return _x._xfs[i >= 0 && i < _x._xfs.Count ? i : 0];
        }

        private (string Text, bool Number, List<(string Text, Font Font)>? Runs) Value(int r, int c)
        {
            var key = Key(r, c);
            if (_values.TryGetValue(key, out var v)) return v;
            v = _cells.TryGetValue(key, out var cell) ? _x.CellValue(cell, XfAt(r, c)) : ("", false, null);
            return _values[key] = v;
        }

        public string Text(int r, int c) => Value(r, c).Text;

        private bool HasText(int r, int c) => Value(r, c).Text.Length > 0;

        private Borders BordersAt(int r, int c)
        {
            var id = XfAt(r, c).BorderId;
            return _x._borders[id >= 0 && id < _x._borders.Count ? id : 0];
        }

        private string? FillAt(int r, int c)
        {
            var id = XfAt(r, c).FillId;
            return _x._fills[id >= 0 && id < _x._fills.Count ? id : 0];
        }

        private Font FontOf(Xf xf) => _x._fonts[xf.FontId >= 0 && xf.FontId < _x._fonts.Count ? xf.FontId : 0];

        // ------------------------------------------------------------------ pages

        public IEnumerable<XlsxPreviewPage> Pages()
        {
            var setup = _root.Elements(S + "pageSetup").LastOrDefault();
            var margins = _root.Elements(S + "pageMargins").LastOrDefault();
            var options = _root.Element(S + "printOptions");
            var (paperW, paperH) = PaperSize((int?)setup?.Attribute("paperSize") ?? 1);
            if ((string?)setup?.Attribute("orientation") == "landscape") (paperW, paperH) = (paperH, paperW);

            var ml = ((double?)margins?.Attribute("left") ?? 0.7) * 96;
            var mr = ((double?)margins?.Attribute("right") ?? 0.7) * 96;
            var mt = ((double?)margins?.Attribute("top") ?? 0.75) * 96;
            var mb = ((double?)margins?.Attribute("bottom") ?? 0.75) * 96;
            var printW = Math.Max(50, paperW - ml - mr);
            var printH = Math.Max(50, paperH - mt - mb);

            var fit = Flag(_root.Element(S + "sheetPr")?.Element(S + "pageSetUpPr")?.Attribute("fitToPage"));
            var fitW = (int?)setup?.Attribute("fitToWidth") ?? 1;
            var fitH = (int?)setup?.Attribute("fitToHeight") ?? 1;
            var scaleSetting = Math.Clamp((double?)setup?.Attribute("scale") ?? 100, 10, 400) / 100;

            var breaks = (_root.Element(S + "rowBreaks")?.Elements(S + "brk") ?? []).Select(b => (int?)b.Attribute("id") ?? 0).Where(b => b > 0).ToHashSet();

            foreach (var (c1, r1, c2, r2) in PrintRanges())
            {
                double contentW = 0;
                for (var c = c1; c <= c2; c++) contentW += ColPx(c);
                double contentH = 0;
                for (var r = r1; r <= r2; r++) contentH += RowPx(r);
                if (contentW <= 0 || contentH <= 0) continue;

                var k = scaleSetting;
                if (fit)
                {
                    k = 1;
                    if (fitW > 0) k = Math.Min(k, printW * fitW / contentW);
                    if (fitH > 0) k = Math.Min(k, printH * fitH / contentH);
                }

                k = Math.Min(k, printW / contentW); // never wider than the paper (columns are not split across pages)

                // Split rows into pages: manual breaks, then whatever no longer fits.
                var start = r1;
                double used = 0;
                for (var r = r1; r <= r2; r++)
                {
                    var h = RowPx(r) * k;
                    if (r > start && used + h > printH + 0.5)
                    {
                        yield return Page(c1, start, c2, r - 1);
                        start = r;
                        used = 0;
                    }

                    used += h;
                    if (breaks.Contains(r) && r < r2)
                    {
                        yield return Page(c1, start, c2, r);
                        start = r + 1;
                        used = 0;
                    }
                }

                if (start <= r2) yield return Page(c1, start, c2, r2);

                XlsxPreviewPage Page(int pc1, int pr1, int pc2, int pr2)
                {
                    var html = RenderPage(pc1, pr1, pc2, pr2, out var w, out var h);
                    var offsetX = ml + (Flag(options?.Attribute("horizontalCentered")) ? Math.Max(0, (printW - w * k) / 2) : 0);
                    var offsetY = mt + (Flag(options?.Attribute("verticalCentered")) ? Math.Max(0, (printH - h * k) / 2) : 0);
                    return new XlsxPreviewPage(_name, paperW, paperH, offsetX, offsetY, k, w, h, html);
                }
            }
        }

        private static (double W, double H) PaperSize(int code) => code switch
        {
            3 => (11 * 96, 17 * 96),
            5 => (8.5 * 96, 14 * 96),
            8 => (297 / 25.4 * 96, 420 / 25.4 * 96),
            9 or 10 => (210 / 25.4 * 96, 297 / 25.4 * 96),
            11 => (148 / 25.4 * 96, 210 / 25.4 * 96),
            12 or 13 => (182 / 25.4 * 96, 257 / 25.4 * 96),
            14 => (8.5 * 96, 13 * 96),
            _ => (8.5 * 96, 11 * 96),
        };

        /// <summary>The sheet's print area (one or more ranges), or everything that has content.</summary>
        private List<(int C1, int R1, int C2, int R2)> PrintRanges()
        {
            var area = _x._names.FirstOrDefault(n => n.Name == "_xlnm.Print_Area" && n.LocalSheet == _index).Value;
            var list = new List<(int, int, int, int)>();
            if (!string.IsNullOrWhiteSpace(area))
            {
                foreach (var part in SplitOutsideQuotes(area))
                {
                    if (Range(part) is { } range) list.Add(range);
                }
            }

            if (list.Count > 0) return list;

            int maxR = 0, maxC = 0;
            foreach (var (r, cells) in _rowCells)
            {
                foreach (var (c, _) in cells)
                {
                    var b = BordersAt(r, c);
                    if (HasText(r, c) || FillAt(r, c) is not null || b.Left is not null || b.Right is not null || b.Top is not null || b.Bottom is not null)
                    {
                        maxR = Math.Max(maxR, r);
                        maxC = Math.Max(maxC, c);
                    }
                }
            }

            foreach (var m in _merges)
            {
                maxR = Math.Max(maxR, m.R2);
                maxC = Math.Max(maxC, m.C2);
            }

            foreach (var d in Drawings())
            {
                maxR = Math.Max(maxR, d.ToRow + 1);
                maxC = Math.Max(maxC, d.ToCol + 1);
            }

            if (maxR > 0 && maxC > 0) list.Add((1, 1, maxC, maxR));
            return list;
        }

        private static IEnumerable<string> SplitOutsideQuotes(string text)
        {
            var quoted = false;
            var start = 0;
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '\'') quoted = !quoted;
                else if (text[i] == ',' && !quoted)
                {
                    yield return text[start..i];
                    start = i + 1;
                }
            }

            yield return text[start..];
        }

        // ------------------------------------------------------------------ one page

        private string RenderPage(int c1, int r1, int c2, int r2, out double width, out double height)
        {
            var xs = new Dictionary<int, double>();
            double x = 0;
            for (var c = c1; c <= c2 + 1; c++) { xs[c] = x; if (c <= c2) x += ColPx(c); }
            var ys = new Dictionary<int, double>();
            double y = 0;
            for (var r = r1; r <= r2 + 1; r++) { ys[r] = y; if (r <= r2) y += RowPx(r); }
            width = x;
            height = y;

            var html = new StringBuilder();
            html.Append("<div class=\"xp-content\" style=\"width:").Append(Num(width)).Append("px;height:").Append(Num(height)).Append("px\">");

            (double L, double T, double W, double H) Rect(int ca, int ra, int cb, int rb)
            {
                ca = Math.Max(ca, c1); ra = Math.Max(ra, r1); cb = Math.Min(cb, c2); rb = Math.Min(rb, r2);
                return (xs[ca], ys[ra], xs[cb + 1] - xs[ca], ys[rb + 1] - ys[ra]);
            }

            int? MergeOf(int r, int c) => _mergeAt.TryGetValue(Key(r, c), out var m) ? m : null;

            // ---- fills
            for (var r = r1; r <= r2; r++)
            {
                if (RowPx(r) <= 0) continue;
                string? runColor = null;
                var runStart = 0;
                for (var c = c1; c <= c2 + 1; c++)
                {
                    string? color = null;
                    if (c <= c2 && ColPx(c) > 0)
                    {
                        if (MergeOf(r, c) is { } mi)
                        {
                            var m = _merges[mi];
                            if (r == Math.Max(m.R1, r1) && c == Math.Max(m.C1, c1) && FillAt(m.R1, m.C1) is { } mergedColor)
                            {
                                var (l, t, w, h) = Rect(m.C1, m.R1, m.C2, m.R2);
                                Box(html, "xp-fill", l, t, w, h, $"background:{mergedColor}");
                            }
                        }
                        else
                        {
                            color = FillAt(r, c);
                        }
                    }

                    if (color != runColor || c > c2)
                    {
                        if (runColor is not null)
                        {
                            var (l, t, w, h) = Rect(runStart, r, c - 1, r);
                            Box(html, "xp-fill", l, t, w, h, $"background:{runColor}");
                        }

                        runColor = color;
                        runStart = c;
                    }
                }
            }

            // ---- borders (each grid edge once; the heavier of the two neighbouring cells wins)
            BorderLine? Heavier(BorderLine? a, BorderLine? b) => a is null ? b : b is null ? a : b.Weight >= a.Weight ? b : a;

            for (var r = r1; r <= r2 + 1; r++)
            {
                var yLine = ys[r];
                BorderLine? run = null;
                var runStart = c1;
                for (var c = c1; c <= c2 + 1; c++)
                {
                    BorderLine? line = null;
                    if (c <= c2 && ColPx(c) > 0)
                    {
                        var above = r - 1 >= r1 && RowPx(r - 1) > 0 ? (r - 1, c) : ((int, int)?)null;
                        var below = r <= r2 && RowPx(r) > 0 ? (r, c) : ((int, int)?)null;
                        var sameMerge = above is not null && below is not null && MergeOf(r - 1, c) is { } ma && MergeOf(r, c) == ma;
                        if (!sameMerge)
                        {
                            line = Heavier(above is { } a ? BordersAt(a.Item1, a.Item2).Bottom : null, below is { } b ? BordersAt(b.Item1, b.Item2).Top : null);
                        }
                    }

                    if (!Equals(line, run) || c > c2)
                    {
                        if (run is not null)
                        {
                            html.Append("<div class=\"xp-b\" style=\"left:").Append(Num(xs[runStart] - run.Width / 2)).Append("px;top:")
                                .Append(Num(yLine - run.Width / 2)).Append("px;width:").Append(Num(xs[c] - xs[runStart] + run.Width)).Append("px;border-top:")
                                .Append(run.Css).Append("\"></div>");
                        }

                        run = line;
                        runStart = c;
                    }
                }
            }

            for (var c = c1; c <= c2 + 1; c++)
            {
                var xLine = xs[c];
                BorderLine? run = null;
                var runStart = r1;
                for (var r = r1; r <= r2 + 1; r++)
                {
                    BorderLine? line = null;
                    if (r <= r2 && RowPx(r) > 0)
                    {
                        var left = c - 1 >= c1 && ColPx(c - 1) > 0 ? (r, c - 1) : ((int, int)?)null;
                        var right = c <= c2 && ColPx(c) > 0 ? (r, c) : ((int, int)?)null;
                        var sameMerge = left is not null && right is not null && MergeOf(r, c - 1) is { } ml && MergeOf(r, c) == ml;
                        if (!sameMerge)
                        {
                            line = Heavier(left is { } a ? BordersAt(a.Item1, a.Item2).Right : null, right is { } b ? BordersAt(b.Item1, b.Item2).Left : null);
                        }
                    }

                    if (!Equals(line, run) || r > r2)
                    {
                        if (run is not null)
                        {
                            html.Append("<div class=\"xp-b\" style=\"left:").Append(Num(xLine - run.Width / 2)).Append("px;top:")
                                .Append(Num(ys[runStart] - run.Width / 2)).Append("px;height:").Append(Num(ys[r] - ys[runStart] + run.Width)).Append("px;border-left:")
                                .Append(run.Css).Append("\"></div>");
                        }

                        run = line;
                        runStart = r;
                    }
                }
            }

            // ---- text
            for (var r = r1; r <= r2; r++)
            {
                if (RowPx(r) <= 0 || !_rowCells.TryGetValue(r, out var cells)) continue;
                foreach (var (c, _) in cells)
                {
                    if (c < c1 || c > c2 || ColPx(c) <= 0) continue;
                    var merge = MergeOf(r, c) is { } mi ? _merges[mi] : ((int C1, int R1, int C2, int R2)?)null;
                    if (merge is { } mm && (mm.R1 != r || mm.C1 != c)) continue;

                    var (text, number, runs) = Value(r, c);
                    if (text.Length == 0) continue;

                    var xf = XfAt(r, c);
                    var font = FontOf(xf);
                    var h = xf.Horizontal ?? "general";
                    if (h == "general") h = number ? "right" : text is "TRUE" or "FALSE" && (string?)_cells[Key(r, c)].Attribute("t") == "b" ? "center" : "left";
                    var v = xf.Vertical ?? "bottom";
                    var wrap = xf.Wrap || h is "justify" or "distributed" || v is "justify" or "distributed";

                    var (left, top, w, hgt) = merge is { } mg ? Rect(mg.C1, mg.R1, mg.C2, mg.R2) : Rect(c, r, c, r);

                    // Unwrapped text spills into empty neighbours, as in Excel.
                    if (merge is null && !wrap && !xf.Shrink && h is "left" or "right" or "center" or "centerContinuous")
                    {
                        double spillLeft = 0, spillRight = 0;
                        if (h != "right")
                        {
                            for (var n = c + 1; n <= c2 && !HasText(r, n) && MergeOf(r, n) is null; n++) spillRight += ColPx(n);
                        }

                        if (h != "left")
                        {
                            for (var n = c - 1; n >= c1 && !HasText(r, n) && MergeOf(r, n) is null; n--) spillLeft += ColPx(n);
                        }

                        if (h is "center" or "centerContinuous")
                        {
                            spillLeft = spillRight = Math.Min(spillLeft, spillRight);
                        }

                        left -= spillLeft;
                        w += spillLeft + spillRight;
                    }

                    var justify = v switch { "top" => "flex-start", "center" => "center", _ => "flex-end" };
                    var align = h switch { "right" => "right", "center" or "centerContinuous" or "distributed" => "center", "justify" => "justify", _ => "left" };
                    var pad = xf.Indent > 0 ? $"padding-{(h == "right" ? "right" : "left")}:{Num(2 + xf.Indent * 9)}px;" : "";

                    html.Append("<div class=\"xp-t ").Append(_x.FontClass(font)).Append("\" style=\"left:").Append(Num(left)).Append("px;top:").Append(Num(top))
                        .Append("px;width:").Append(Num(w)).Append("px;height:").Append(Num(hgt)).Append("px;justify-content:").Append(justify).Append(';').Append(pad).Append("\">");

                    html.Append(wrap
                        ? $"<div class=\"xp-w\" style=\"text-align:{align}\">"
                        : $"<div class=\"xp-n\" style=\"justify-content:{(align == "right" ? "flex-end" : align == "center" ? "center" : "flex-start")}\"{(xf.Shrink ? " data-fit" : "")}>");

                    if (runs is null)
                    {
                        html.Append("<span>").Append(Enc(text)).Append("</span>");
                    }
                    else
                    {
                        html.Append("<span>");
                        foreach (var (runText, runFont) in runs)
                        {
                            html.Append("<span class=\"").Append(_x.FontClass(runFont)).Append("\">").Append(Enc(runText)).Append("</span>");
                        }

                        html.Append("</span>");
                    }

                    html.Append("</div></div>");
                }
            }

            // ---- pictures, text boxes, lines
            var originX = AbsX(c1 - 1);
            var originY = AbsY(r1 - 1);
            var pageTop = originY;
            var pageBottom = originY + height;
            foreach (var d in Drawings())
            {
                if (d.Y + d.H < pageTop - 0.5 || d.Y > pageBottom + 0.5) continue;
                html.Append(d.Html(d.X - originX, d.Y - originY));
            }

            // ---- form controls (check boxes, drop-downs, labels)
            foreach (var control in Controls())
            {
                if (control.Y + control.H < pageTop - 0.5 || control.Y > pageBottom + 0.5) continue;
                html.Append(control.Html(control.X - originX, control.Y - originY));
            }

            html.Append("</div>");
            return html.ToString();
        }

        private static void Box(StringBuilder html, string css, double l, double t, double w, double h, string style) =>
            html.Append("<div class=\"").Append(css).Append("\" style=\"left:").Append(Num(l)).Append("px;top:").Append(Num(t))
                .Append("px;width:").Append(Num(w)).Append("px;height:").Append(Num(h)).Append("px;").Append(style).Append("\"></div>");

        // ------------------------------------------------------------------ drawings

        private sealed record DrawingObject(double X, double Y, double W, double H, int ToCol, int ToRow, Func<double, double, string> Html);

        private List<DrawingObject> Drawings()
        {
            if (_drawings is not null) return _drawings;
            _drawings = [];

            foreach (var (_, type, path) in _x.Rels(_path))
            {
                if (type != RelDrawing || _x.Xml(path)?.Root is not { } wsDr) continue;
                var rels = _x.Rels(path).ToDictionary(r => r.Id, r => r.Path, StringComparer.Ordinal);

                foreach (var element in wsDr.Elements())
                {
                    foreach (var anchor in Unwrap(element))
                    {
                        var rect = AnchorRect(anchor);
                        if (rect is null) continue;
                        var (ax, ay, aw, ah, toCol, toRow) = rect.Value;

                        foreach (var content in anchor.Elements())
                        {
                            switch (content.Name.LocalName)
                            {
                                case "sp":
                                case "pic":
                                case "cxnSp":
                                    Remember(content);
                                    if (ObjectHtml(content, rels) is { } render)
                                        _drawings.Add(new DrawingObject(ax, ay, aw, ah, toCol, toRow, (l, t) => render(l, t, aw, ah)));
                                    break;
                                case "grpSp":
                                    AddGroup(content, rels, ax, ay, aw, ah, toCol, toRow);
                                    break;
                            }
                        }
                    }
                }
            }

            return _drawings;
        }

        private void Remember(XElement content)
        {
            var id = (string?)content.Descendants(Xdr + "cNvPr").FirstOrDefault()?.Attribute("id");
            if (id is not null) _shapesById[id] = content;
        }

        /// <summary>Group shapes: children are placed by mapping the group's child coordinate space onto the anchor.</summary>
        private void AddGroup(XElement group, Dictionary<string, string> rels, double ax, double ay, double aw, double ah, int toCol, int toRow)
        {
            var xfrm = group.Element(Xdr + "grpSpPr")?.Element(A + "xfrm");
            var chOff = xfrm?.Element(A + "chOff");
            var chExt = xfrm?.Element(A + "chExt");
            double cx0 = (double?)chOff?.Attribute("x") ?? 0, cy0 = (double?)chOff?.Attribute("y") ?? 0;
            double cw = (double?)chExt?.Attribute("cx") ?? 1, ch = (double?)chExt?.Attribute("cy") ?? 1;
            if (cw <= 0) cw = 1;
            if (ch <= 0) ch = 1;

            foreach (var child in group.Elements())
            {
                if (child.Name.LocalName is not ("sp" or "pic" or "cxnSp")) continue;
                Remember(child);
                var cxfrm = child.Descendants(A + "xfrm").FirstOrDefault();
                var off = cxfrm?.Element(A + "off");
                var ext = cxfrm?.Element(A + "ext");
                if (off is null || ext is null) continue;
                var x = ax + ((double)off.Attribute("x")! - cx0) / cw * aw;
                var y = ay + ((double)off.Attribute("y")! - cy0) / ch * ah;
                var w = (double)ext.Attribute("cx")! / cw * aw;
                var h = (double)ext.Attribute("cy")! / ch * ah;
                if (ObjectHtml(child, rels) is { } render)
                    _drawings!.Add(new DrawingObject(x, y, w, h, toCol, toRow, (l, t) => render(l, t, w, h)));
            }
        }

        /// <summary>mc:AlternateContent → the Choice we understand (a14/x14 are fine), else the Fallback.</summary>
        private static IEnumerable<XElement> Unwrap(XElement element)
        {
            if (element.Name != Mc + "AlternateContent")
            {
                return element.Name.LocalName is "twoCellAnchor" or "oneCellAnchor" or "absoluteAnchor" ? [element] : [];
            }

            var choice = element.Elements(Mc + "Choice").FirstOrDefault();
            var chosen = choice ?? element.Element(Mc + "Fallback");
            return chosen?.Elements().Where(e => e.Name.LocalName is "twoCellAnchor" or "oneCellAnchor" or "absoluteAnchor") ?? [];
        }

        private (double X, double Y, double W, double H, int ToCol, int ToRow)? AnchorRect(XElement anchor)
        {
            (double X, double Y, int Col, int Row) Point(XElement p)
            {
                var col = (int?)p.Element(Xdr + "col") ?? 0;
                var row = (int?)p.Element(Xdr + "row") ?? 0;
                var colOff = Math.Min(((double?)p.Element(Xdr + "colOff") ?? 0) / EmuPerPx, ColPx(col + 1));
                var rowOff = Math.Min(((double?)p.Element(Xdr + "rowOff") ?? 0) / EmuPerPx, RowPx(row + 1));
                return (AbsX(col) + colOff, AbsY(row) + rowOff, col, row);
            }

            switch (anchor.Name.LocalName)
            {
                case "twoCellAnchor":
                    {
                        if (anchor.Element(Xdr + "from") is not { } f || anchor.Element(Xdr + "to") is not { } t) return null;
                        var a = Point(f);
                        var b = Point(t);
                        return (a.X, a.Y, Math.Max(0, b.X - a.X), Math.Max(0, b.Y - a.Y), b.Col, b.Row);
                    }
                case "oneCellAnchor":
                    {
                        if (anchor.Element(Xdr + "from") is not { } f) return null;
                        var a = Point(f);
                        var ext = anchor.Element(Xdr + "ext");
                        var w = ((double?)ext?.Attribute("cx") ?? 0) / EmuPerPx;
                        var h = ((double?)ext?.Attribute("cy") ?? 0) / EmuPerPx;
                        return (a.X, a.Y, w, h, a.Col + 1, a.Row + 1);
                    }
                case "absoluteAnchor":
                    {
                        var pos = anchor.Element(Xdr + "pos");
                        var ext = anchor.Element(Xdr + "ext");
                        var x = ((double?)pos?.Attribute("x") ?? 0) / EmuPerPx;
                        var y = ((double?)pos?.Attribute("y") ?? 0) / EmuPerPx;
                        return (x, y, ((double?)ext?.Attribute("cx") ?? 0) / EmuPerPx, ((double?)ext?.Attribute("cy") ?? 0) / EmuPerPx, 0, 0);
                    }
                default:
                    return null;
            }
        }

        /// <summary>HTML for a picture, shape (with text) or connector line; null for hidden or unsupported objects.</summary>
        private Func<double, double, double, double, string>? ObjectHtml(XElement content, Dictionary<string, string> rels)
        {
            var nv = content.Descendants(Xdr + "cNvPr").FirstOrDefault();
            if (Flag(nv?.Attribute("hidden"))) return null; // form-control shadows and hidden shapes

            var spPr = content.Element(Xdr + "spPr");
            var geometry = (string?)spPr?.Element(A + "prstGeom")?.Attribute("prst") ?? "rect";
            var xfrm = spPr?.Element(A + "xfrm");
            var flipH = Flag(xfrm?.Attribute("flipH"));
            var flipV = Flag(xfrm?.Attribute("flipV"));
            var rotation = ((double?)xfrm?.Attribute("rot") ?? 0) / 60000;
            var style = content.Element(Xdr + "style");

            if (content.Name.LocalName == "pic")
            {
                var embed = (string?)content.Descendants(A + "blip").FirstOrDefault()?.Attribute(R + "embed");
                if (embed is null || !rels.TryGetValue(embed, out var mediaPath) || _x.MediaUrl(mediaPath) is not { } url) return null;
                var alt = (string?)nv?.Attribute("descr") ?? (string?)nv?.Attribute("name") ?? "";
                return (l, t, w, h) => $"<img class=\"xp-img\" src=\"{Enc(url)}\" alt=\"{Enc(alt)}\" style=\"left:{Num(l)}px;top:{Num(t)}px;width:{Num(w)}px;height:{Num(h)}px{Rotate(rotation)}\">";
            }

            var (lineColor, lineWidth, lineDash) = Outline(spPr, style);

            if (content.Name.LocalName == "cxnSp" || geometry is "line" or "straightConnector1")
            {
                if (lineColor is null) return null;
                return (l, t, w, h) =>
                {
                    double x1 = flipH ? w : 0, x2 = flipH ? 0 : w, y1 = flipV ? h : 0, y2 = flipV ? 0 : h;
                    var pad = lineWidth;
                    return $"<svg class=\"xp-svg\" style=\"left:{Num(l - pad)}px;top:{Num(t - pad)}px;width:{Num(w + 2 * pad)}px;height:{Num(h + 2 * pad)}px\" viewBox=\"{Num(-pad)} {Num(-pad)} {Num(w + 2 * pad)} {Num(h + 2 * pad)}\">"
                        + $"<line x1=\"{Num(x1)}\" y1=\"{Num(y1)}\" x2=\"{Num(x2)}\" y2=\"{Num(y2)}\" stroke=\"{lineColor}\" stroke-width=\"{Num(lineWidth)}\"{(lineDash ? " stroke-dasharray=\"4 3\"" : "")}/></svg>";
                };
            }

            var fill = Fill(spPr, style);
            var text = TextHtml(content.Element(Xdr + "txBody"), style);
            if (fill is null && lineColor is null && text is null) return null;

            var radius = geometry switch { "ellipse" => "50%", "roundRect" => "8px", _ => null };
            return (l, t, w, h) =>
            {
                var css = new StringBuilder();
                css.Append("left:").Append(Num(l)).Append("px;top:").Append(Num(t)).Append("px;width:").Append(Num(w)).Append("px;height:").Append(Num(h)).Append("px;");
                if (fill is not null) css.Append("background:").Append(fill).Append(';');
                if (lineColor is not null) css.Append("border:").Append(Num(lineWidth)).Append(lineDash ? "px dashed " : "px solid ").Append(lineColor).Append(';');
                if (radius is not null) css.Append("border-radius:").Append(radius).Append(';');
                css.Append(Rotate(rotation));
                return $"<div class=\"xp-shape\" style=\"{css}\">{text}</div>";
            };
        }

        private static string Rotate(double degrees) => degrees == 0 ? "" : $";transform:rotate({Num(degrees)}deg)";

        private string? Fill(XElement? spPr, XElement? style)
        {
            if (spPr?.Element(A + "noFill") is not null) return null;
            if (spPr?.Element(A + "solidFill") is { } solid) return _x.DrawingColor(solid);
            if (spPr?.Element(A + "gradFill") is { } grad) return _x.DrawingColor(grad.Descendants(A + "gs").FirstOrDefault());
            var fillRef = style?.Element(A + "fillRef");
            return fillRef is not null && ((int?)fillRef.Attribute("idx") ?? 0) > 0 ? _x.DrawingColor(fillRef) : null;
        }

        private (string? Color, double Width, bool Dash) Outline(XElement? spPr, XElement? style)
        {
            var ln = spPr?.Element(A + "ln");
            var width = Math.Max(0.75, ((double?)ln?.Attribute("w") ?? 9525) / EmuPerPx);
            var dash = (string?)ln?.Element(A + "prstDash")?.Attribute("val") is { } d && d != "solid";
            if (ln?.Element(A + "noFill") is not null) return (null, width, dash);
            if (ln?.Element(A + "solidFill") is { } solid) return (_x.DrawingColor(solid), width, dash);
            var lnRef = style?.Element(A + "lnRef");
            return lnRef is not null && ((int?)lnRef.Attribute("idx") ?? 0) > 0 ? (_x.DrawingColor(lnRef), width, dash) : (null, width, dash);
        }

        /// <summary>DrawingML text body → positioned paragraphs (insets, vertical anchor, wrapping, runs).</summary>
        private string? TextHtml(XElement? txBody, XElement? style)
        {
            if (txBody is null) return null;
            var paragraphs = txBody.Elements(A + "p").ToList();
            if (!paragraphs.SelectMany(p => p.Descendants(A + "t")).Any(t => t.Value.Trim().Length > 0)) return null;

            var body = txBody.Element(A + "bodyPr");
            double Inset(string name, double fallback) => ((double?)body?.Attribute(name) ?? fallback) / EmuPerPx;
            var anchor = (string?)body?.Attribute("anchor") switch { "ctr" => "center", "b" => "flex-end", _ => "flex-start" };
            var noWrap = (string?)body?.Attribute("wrap") == "none";
            var clip = (string?)body?.Attribute("vertOverflow") == "clip";
            var defaultColor = _x.DrawingColor(style?.Element(A + "fontRef")) ?? "#000000";

            var html = new StringBuilder();
            html.Append("<div class=\"xp-tx\" style=\"padding:").Append(Num(Inset("tIns", 45720))).Append("px ").Append(Num(Inset("rIns", 91440))).Append("px ")
                .Append(Num(Inset("bIns", 45720))).Append("px ").Append(Num(Inset("lIns", 91440))).Append("px;justify-content:").Append(anchor)
                .Append(noWrap ? ";white-space:pre" : "").Append(clip ? ";overflow:hidden" : "").Append("\">");

            foreach (var p in paragraphs)
            {
                var pPr = p.Element(A + "pPr");
                var align = (string?)pPr?.Attribute("algn") switch { "ctr" => "center", "r" => "right", "just" or "dist" => "justify", _ => "left" };
                var defRPr = pPr?.Element(A + "defRPr");
                html.Append("<p style=\"text-align:").Append(align).Append("\">");
                var any = false;
                foreach (var node in p.Elements())
                {
                    switch (node.Name.LocalName)
                    {
                        case "r":
                        case "fld":
                            var t = node.Element(A + "t")?.Value ?? "";
                            html.Append("<span style=\"").Append(RunCss(node.Element(A + "rPr"), defRPr, defaultColor)).Append("\">").Append(Enc(t)).Append("</span>");
                            any = true;
                            break;
                        case "br":
                            html.Append("<br>");
                            break;
                    }
                }

                if (!any)
                {
                    // Empty paragraph: keep its line height.
                    html.Append("<span style=\"").Append(RunCss(p.Element(A + "endParaRPr"), defRPr, defaultColor)).Append("\">&#8203;</span>");
                }

                html.Append("</p>");
            }

            html.Append("</div>");
            return html.ToString();
        }

        private string RunCss(XElement? rPr, XElement? defRPr, string defaultColor)
        {
            var size = ((double?)rPr?.Attribute("sz") ?? (double?)defRPr?.Attribute("sz") ?? 1100) / 100;
            var bold = (string?)rPr?.Attribute("b") ?? (string?)defRPr?.Attribute("b");
            var italic = (string?)rPr?.Attribute("i") ?? (string?)defRPr?.Attribute("i");
            var underline = (string?)rPr?.Attribute("u") ?? (string?)defRPr?.Attribute("u");
            var typeface = (string?)rPr?.Element(A + "latin")?.Attribute("typeface") ?? (string?)defRPr?.Element(A + "latin")?.Attribute("typeface");
            typeface = typeface switch { null or "+mn-lt" => _x._minorFont, "+mj-lt" => _x._majorFont, _ => typeface };
            var color = _x.DrawingColor(rPr?.Element(A + "solidFill")) ?? _x.DrawingColor(defRPr?.Element(A + "solidFill")) ?? defaultColor;
            return $"font-family:{FontFamily(typeface)};font-size:{Num(size * PxPerPt)}px;color:{color}"
                + (bold is "1" or "true" ? ";font-weight:700" : "") + (italic is "1" or "true" ? ";font-style:italic" : "")
                + (underline is not null and not "none" ? ";text-decoration:underline" : "");
        }

        // ------------------------------------------------------------------ form controls

        private List<DrawingObject>? _controls;

        private List<DrawingObject> Controls()
        {
            if (_controls is not null) return _controls;
            _controls = [];
            Drawings(); // fills _shapesById (labels live on the drawing shapes)
            var rels = _x.Rels(_path).Where(r => r.Type == RelCtrlProp).ToDictionary(r => r.Id, r => r.Path, StringComparer.Ordinal);

            foreach (var control in _root.Descendants(S + "control"))
            {
                var controlPr = control.Element(S + "controlPr");
                if (controlPr is null || (string?)controlPr.Attribute("print") is "0" or "false") continue;
                var anchorEl = controlPr.Element(S + "anchor");
                var from = anchorEl?.Element(S + "from");
                var to = anchorEl?.Element(S + "to");
                if (from is null || to is null) continue;

                var a = ControlPoint(from);
                var b = ControlPoint(to);
                var (x, y, w, h) = (a.X, a.Y, Math.Max(0, b.X - a.X), Math.Max(0, b.Y - a.Y));

                var relId = (string?)control.Attribute(R + "id");
                var props = relId is not null && rels.TryGetValue(relId, out var propsPath) ? _x.Xml(propsPath)?.Root : null;
                var kind = (string?)props?.Attribute("objectType") ?? "";
                var shapeId = (string?)control.Attribute("shapeId");
                var shape = shapeId is not null && _shapesById.TryGetValue(shapeId, out var sp) ? sp : null;
                var label = shape is null ? "" : string.Concat(shape.Descendants(A + "t").Select(t => t.Value));
                var labelCss = RunCss(shape?.Descendants(A + "rPr").FirstOrDefault(), null, "#000000");
                if (shape?.Descendants(A + "rPr").FirstOrDefault() is null) labelCss = $"font-family:Tahoma,Arial,sans-serif;font-size:{Num(8 * PxPerPt)}px;color:#000";

                Func<double, double, string>? render = kind switch
                {
                    "CheckBox" or "Radio" => (l, t) =>
                    {
                        var on = (string?)props!.Attribute("checked") is "Checked" or "Mixed";
                        var flat = Flag(props.Attribute("noThreeD"));
                        var box = kind == "Radio" ? "xp-radio" : "xp-check";
                        return $"<div class=\"xp-ctl\" style=\"left:{Num(l)}px;top:{Num(t)}px;width:{Num(w)}px;height:{Num(h)}px\">"
                            + $"<span class=\"{box}{(flat ? "" : " xp-3d")}{(on ? " on" : "")}\"></span><span class=\"xp-lbl\" style=\"{labelCss}\">{Enc(label.Trim())}</span></div>";
                    },
                    "Drop" or "List" => (l, t) =>
                    {
                        var sel = (int?)props!.Attribute("sel") ?? 0;
                        var item = sel > 0 ? ListItem((string?)props.Attribute("fmlaRange"), sel) : "";
                        var arrow = (double?)props.Attribute("dx") ?? 16;
                        return $"<div class=\"xp-drop\" style=\"left:{Num(l)}px;top:{Num(t)}px;width:{Num(w)}px;height:{Num(h)}px\">"
                            + $"<span class=\"xp-drop-text\">{Enc(item)}</span><span class=\"xp-drop-btn\" style=\"width:{Num(arrow)}px\"></span></div>";
                    },
                    "Label" or "GBox" or "Button" => label.Trim().Length == 0 ? null : (l, t) =>
                        $"<div class=\"xp-ctl{(kind == "Button" ? " xp-button" : kind == "GBox" ? " xp-gbox" : "")}\" style=\"left:{Num(l)}px;top:{Num(t)}px;width:{Num(w)}px;height:{Num(h)}px\"><span class=\"xp-lbl\" style=\"{labelCss}\">{Enc(label.Trim())}</span></div>",
                    _ => null,
                };

                if (render is not null)
                {
                    _controls.Add(new DrawingObject(x, y, w, h, b.Col, b.Row, render));
                }
            }

            return _controls;

            (double X, double Y, int Col, int Row) ControlPoint(XElement p)
            {
                var col = (int?)p.Element(Xdr + "col") ?? 0;
                var row = (int?)p.Element(Xdr + "row") ?? 0;
                var colOff = Math.Min(((double?)p.Element(Xdr + "colOff") ?? 0) / EmuPerPx, ColPx(col + 1));
                var rowOff = Math.Min(((double?)p.Element(Xdr + "rowOff") ?? 0) / EmuPerPx, RowPx(row + 1));
                return (AbsX(col) + colOff, AbsY(row) + rowOff, col, row);
            }
        }

        /// <summary>Item <paramref name="index"/> (1-based) of a drop-down's list range: "Q11:Q217", "'Sheet'!$A$1:$A$9" or a defined name.</summary>
        private string ListItem(string? range, int index)
        {
            if (string.IsNullOrWhiteSpace(range)) return "";
            if (!range.Contains(':') && !range.Contains('!') && Range(range) is null || _x._names.Any(n => n.Name == range))
            {
                var named = _x._names.FirstOrDefault(n => n.Name == range && n.LocalSheet == _index).Value
                    ?? _x._names.FirstOrDefault(n => n.Name == range && n.LocalSheet is null).Value;
                if (named is not null) range = named;
            }

            var sheet = _name;
            var bang = range.LastIndexOf('!');
            if (bang > 0) sheet = range[..bang].Trim('\'', '=').Replace("''", "'", StringComparison.Ordinal);
            if (Range(range) is not { } r) return "";

            var vertical = r.C1 == r.C2;
            var (row, col) = vertical ? (r.R1 + index - 1, r.C1) : (r.R1, r.C1 + index - 1);
            if (row > r.R2 || col > r.C2) return "";
            return string.Equals(sheet, _name, StringComparison.OrdinalIgnoreCase) ? Text(row, col) : _x.CellText(sheet, row, col);
        }
    }
}