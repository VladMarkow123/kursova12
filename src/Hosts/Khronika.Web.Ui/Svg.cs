using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Components;

namespace Khronika.Web.Ui;

/// <summary>SVG &lt;text&gt; (у Razor-блоках коду тег &lt;text&gt; зарезервований), з HTML-екрануванням.</summary>
public static class Svg
{
    public static MarkupString Text(string css, double x, double y, string content, string? anchor = null) =>
        new($"<text class=\"{css}\" x=\"{F(x)}\" y=\"{F(y)}\"{(anchor is null ? "" : $" text-anchor=\"{anchor}\"")}>{WebUtility.HtmlEncode(content)}</text>");

    public static string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
}
