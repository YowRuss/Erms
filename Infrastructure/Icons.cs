using System.Net;
using Microsoft.AspNetCore.Html;

namespace Erms.Infrastructure;

/// <summary>Inline stroke icons for Razor views: @Icons.Render("calendar", "h-5 w-5").</summary>
public static class Icons
{
    private static readonly Dictionary<string, string> Paths = new(StringComparer.Ordinal)
    {
        ["home"] = "M3 10.5 12 3l9 7.5V20a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z",
        ["briefcase"] = "M4 7h16a1 1 0 0 1 1 1v11a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V8a1 1 0 0 1 1-1zM9 7V5a1 1 0 0 1 1-1h4a1 1 0 0 1 1 1v2M3 13h18",
        ["banknote"] = "M2 7h20a1 1 0 0 1 1 1v8a1 1 0 0 1-1 1H2a1 1 0 0 1-1-1V8a1 1 0 0 1 1-1zM12 9.5a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5zM5 10v4M19 10v4",
        ["trending-up"] = "M3 17l6-6 4 4 7-7M21 8v5h-5",
        ["book"] = "M4 5.5A2.5 2.5 0 0 1 6.5 3H20v15H6.5A2.5 2.5 0 0 0 4 20.5zM4 20.5V5.5M20 18v3H6.5M8.5 7.5h7",
        ["calendar"] = "M5 5h14a1 1 0 0 1 1 1v14a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1zM4 10h16M8 3v4M16 3v4",
        ["map"] = "M12 21s-7-6.2-7-11a7 7 0 1 1 14 0c0 4.8-7 11-7 11zM12 12.5a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5z",
        ["lock"] = "M6 11h12a1 1 0 0 1 1 1v8a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1v-8a1 1 0 0 1 1-1zM8 11V8a4 4 0 0 1 8 0v3",
        ["logout"] = "M15 4h3a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-3M10 17l5-5-5-5M15 12H3",
        ["menu"] = "M4 6h16M4 12h16M4 18h16",
        ["x"] = "M6 6l12 12M18 6 6 18",
        ["search"] = "M11 18a7 7 0 1 0 0-14 7 7 0 0 0 0 14zM20 20l-4.2-4.2",
        ["plus"] = "M12 5v14M5 12h14",
        ["pencil"] = "M4 20h4L19 9l-4-4L4 16zM13.5 6.5l4 4",
        ["trash"] = "M4 7h16M10 11v6M14 11v6M6 7l1 13h10l1-13M9 7V4h6v3",
        ["upload"] = "M12 15V4M7 9l5-5 5 5M4 15v4a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1v-4",
        ["download"] = "M12 4v11M7 10l5 5 5-5M4 15v4a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1v-4",
        ["users"] = "M16 20v-1a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v1M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM22 20v-1a4 4 0 0 0-3-3.9M16 3.1a4 4 0 0 1 0 7.8",
        ["user"] = "M20 21v-1a5 5 0 0 0-5-5H9a5 5 0 0 0-5 5v1M12 12a4.5 4.5 0 1 0 0-9 4.5 4.5 0 0 0 0 9z",
        ["user-off"] = "M17 21v-1a5 5 0 0 0-5-5H7a5 5 0 0 0-5 5v1M9.5 12a4.5 4.5 0 1 0 0-9 4.5 4.5 0 0 0 0 9zM17 8l5 5M22 8l-5 5",
        ["chalkboard"] = "M3 4h18v12H3zM8 20l2-4M16 20l-2-4M7 9h6M7 12h3",
        ["clipboard"] = "M9 4h6v3H9zM9 5H6a1 1 0 0 0-1 1v14a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V6a1 1 0 0 0-1-1h-3M8.5 12h7M8.5 16h5",
        ["check-circle"] = "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM8 12.5l2.5 2.5L16 9.5",
        ["alert"] = "M12 4 2.5 20h19zM12 10v4.5M12 17.5v.01",
        ["info"] = "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM12 11v5.5M12 7.8v.01",
        ["eye"] = "M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12zM12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z",
        ["chevron-left"] = "M15 5l-7 7 7 7",
        ["chevron-right"] = "M9 5l7 7-7 7",
        ["chevron-down"] = "M6 9l6 6 6-6",
        ["database"] = "M12 8c4.4 0 8-1.3 8-3s-3.6-3-8-3-8 1.3-8 3 3.6 3 8 3zM4 5v14c0 1.7 3.6 3 8 3s8-1.3 8-3V5M4 12c0 1.7 3.6 3 8 3s8-1.3 8-3",
        ["school"] = "M3 9l9-5 9 5-9 5zM7 11.2V16c0 1.1 2.2 3 5 3s5-1.9 5-3v-4.8M21 9v6",
        ["sparkles"] = "M12 3l1.8 4.7L18.5 9.5l-4.7 1.8L12 16l-1.8-4.7L5.5 9.5l4.7-1.8zM19 15l.8 2.2L22 18l-2.2.8L19 21l-.8-2.2L16 18l2.2-.8z",
        ["shield"] = "M12 3l8 3v6c0 4.5-3.4 8.4-8 9-4.6-.6-8-4.5-8-9V6zM8.5 12l2.5 2.5 4.5-5",
        ["arrow-right"] = "M5 12h14M13 6l6 6-6 6",
        ["scale"] = "M12 3v18M7 21h10M5 7h14M5 7l-3 7a3 3 0 0 0 6 0zM19 7l-3 7a3 3 0 0 0 6 0z",
        ["history"] = "M3 12a9 9 0 1 0 3-6.7M3 4v4h4M12 7.5V12l3 2",
        ["id-card"] = "M3 6h18v12H3zM8.5 12.5a2 2 0 1 0 0-4 2 2 0 0 0 0 4zM5.5 16c.4-1.5 1.6-2.3 3-2.3s2.6.8 3 2.3M14 10h4M14 13.5h3",
        ["mail"] = "M4 6h16v12H4zM4 7l8 6 8-6",
        ["phone"] = "M6.6 3.5 9 3l1.5 4.2-2 1.4a11 11 0 0 0 6.9 6.9l1.4-2L21 15l-.5 2.4A2 2 0 0 1 18.6 19 15.6 15.6 0 0 1 5 5.4a2 2 0 0 1 1.6-1.9z",
        ["filter"] = "M4 5h16l-6 8v5l-4 2v-7z",
        ["calendar-check"] = "M4 6h16v15H4zM4 10h16M8 3v4M16 3v4M9 15.5l2 2 4-4",
        ["clock"] = "M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 7.5V12l3 2",
    };

    public static IHtmlContent Render(string name, string cssClass = "h-5 w-5", double strokeWidth = 1.8)
    {
        var d = Paths.TryGetValue(name, out var path) ? path : Paths["info"];
        return new HtmlString(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" " +
            $"stroke-width=\"{strokeWidth.ToString(System.Globalization.CultureInfo.InvariantCulture)}\" stroke-linecap=\"round\" stroke-linejoin=\"round\" " +
            $"class=\"{WebUtility.HtmlEncode(cssClass)}\" aria-hidden=\"true\"><path d=\"{d}\"/></svg>");
    }

    // Solid (filled) icons. Shapes use currentColor; "hole" details are drawn in white.
    private const string FileShape = "M6.5 2.5H14l5 5v12.5a1.5 1.5 0 0 1-1.5 1.5h-11A1.5 1.5 0 0 1 5 20V4a1.5 1.5 0 0 1 1.5-1.5z";

    private static readonly Dictionary<string, string> SolidShapes = new(StringComparer.Ordinal)
    {
        ["users"] =
            "<path fill=\"currentColor\" d=\"M9 4.5a3.4 3.4 0 1 1 0 6.8 3.4 3.4 0 0 1 0-6.8zM2.5 19.5c0-3.6 2.9-6 6.5-6s6.5 2.4 6.5 6z\"/>" +
            "<path fill=\"currentColor\" opacity=\".7\" d=\"M16.5 5.8a2.8 2.8 0 1 1 0 5.6 2.8 2.8 0 0 1 0-5.6zM15.4 13.4c3.6-.4 6.6 1.9 6.6 6.1h-4.9c0-2.4-.6-4.4-1.7-6.1z\"/>",
        ["file-user"] =
            $"<path fill=\"currentColor\" d=\"{FileShape}\"/>" +
            "<circle cx=\"12\" cy=\"11.3\" r=\"2.3\" fill=\"#fff\"/><path fill=\"#fff\" d=\"M8 18.2c.5-2.1 2-3.3 4-3.3s3.5 1.2 4 3.3z\"/>",
        ["file-chart"] =
            $"<path fill=\"currentColor\" d=\"{FileShape}\"/>" +
            "<path fill=\"#fff\" d=\"M8 14h2.2v4.2H8zM11 11h2.2v7.2H11zM14 15.5h2.2v2.7H14z\"/>",
        ["folder"] =
            "<path fill=\"currentColor\" d=\"M2.5 6.5A1.5 1.5 0 0 1 4 5h5.2l2 2.2H20a1.5 1.5 0 0 1 1.5 1.5v9.8A1.5 1.5 0 0 1 20 20H4a1.5 1.5 0 0 1-1.5-1.5z\"/>",
        ["envelope"] =
            "<path fill=\"currentColor\" d=\"M3 6.5A1.5 1.5 0 0 1 4.5 5h15A1.5 1.5 0 0 1 21 6.5v.4l-9 5.7-9-5.7zM3 8.9l9 5.7 9-5.7v8.6a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5z\"/>",
        ["phone"] =
            "<path fill=\"currentColor\" d=\"M6.6 3.5 9 3l1.5 4.2-2 1.4a11 11 0 0 0 6.9 6.9l1.4-2L21 15l-.5 2.4A2 2 0 0 1 18.6 19 15.6 15.6 0 0 1 5 5.4a2 2 0 0 1 1.6-1.9z\"/>",
        ["briefcase"] =
            "<path fill=\"currentColor\" fill-rule=\"evenodd\" d=\"M9 4h6a1.5 1.5 0 0 1 1.5 1.5V7H19a2 2 0 0 1 2 2v3H3V9a2 2 0 0 1 2-2h2.5V5.5A1.5 1.5 0 0 1 9 4zm.5 3h5V6h-5zM3 13.5h18V18a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z\"/>",
        ["id-badge"] =
            "<path fill=\"currentColor\" fill-rule=\"evenodd\" d=\"M3.5 5h17A1.5 1.5 0 0 1 22 6.5v11a1.5 1.5 0 0 1-1.5 1.5h-17A1.5 1.5 0 0 1 2 17.5v-11A1.5 1.5 0 0 1 3.5 5zM5 8v8h1.2V8zm2.4 0v8h.8V8zm2 0v8h1.6V8zm2.8 0v8h.8V8zm2 0v8H16V8zm2.8 0v8h.8V8zm2 0v8h.8V8z\"/>",
        ["file"] =
            $"<path fill=\"currentColor\" d=\"{FileShape}\"/><path fill=\"#fff\" d=\"M8.5 12h7v1.4h-7zM8.5 15h5v1.4h-5z\"/>",
    };

    /// <summary>Filled icon variant: @Icons.Solid("folder", "h-4 w-4 text-slate-500").</summary>
    public static IHtmlContent Solid(string name, string cssClass = "h-5 w-5")
    {
        var inner = SolidShapes.TryGetValue(name, out var shapes) ? shapes : SolidShapes["file"];
        return new HtmlString(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\" class=\"{WebUtility.HtmlEncode(cssClass)}\" aria-hidden=\"true\">{inner}</svg>");
    }
}