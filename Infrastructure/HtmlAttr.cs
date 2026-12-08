using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Html;

namespace Erms.Infrastructure;

/// <summary>
/// Optional attributes for plain HTML elements. Razor always renders data-* attributes, even when the value
/// is null, so <c>&lt;div @HtmlAttr.Optional("data-show-if", rule)&gt;</c> is used to leave them out entirely.
/// </summary>
public static class HtmlAttr
{
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All); // keeps Ñ readable, like the views

    public static IHtmlContent Optional(string name, string? value) =>
        value is null
            ? HtmlString.Empty
            : new HtmlString($" {name}=\"{Encoder.Encode(value)}\"");
}