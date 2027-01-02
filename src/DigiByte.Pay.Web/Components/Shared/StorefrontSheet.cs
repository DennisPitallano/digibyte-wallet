using System.Globalization;
using System.Text;
using QRCoder;

namespace DigiByte.Pay.Web.Components.Shared;

/// <summary>
/// Draws one printed sheet of storefront signs as SVG, sized in millimetres (specs/045 research R9). Everything fits
/// 190 × 259 mm, which is inside both A4 and US Letter. The preview, the print and the PNG are this one drawing.
/// </summary>
public static class StorefrontSheet
{
    public const double Width = 190;
    public const double Height = 259;

    /// <summary>One sign's size: <paramref name="Code"/> is the width of the QR code itself, without its quiet zone.</summary>
    public sealed record Layout(double W, double H, double Code, double Header, double Name, double Head, double Small);

    public static Layout LayoutFor(string format) => format switch
    {
        "card" => new(105, 148, 65, 36, 8, 6, 3.4),
        "tent" => new(100, 125, 60, 30, 7.5, 5.5, 3.2),
        "stickers" => new(60, 62, 36, 11, 3.8, 3, 2.2),
        _ => new(Width, Height, 150, 50, 14, 10, 5.5),
    };

    private const int QuietModules = 4; // QRCoder's matrix already includes them

    /// <summary>How much a sign's contents shrink to leave room for a border.</summary>
    private const double Framed = 0.92;

    /// <param name="steps">What the code is for, when it isn't to pay.</param>
    public static string Render(StorefrontDesign design, string storeName, string url, bool isTest, string? steps = null)
    {
        var layout = LayoutFor(design.Format);
        var svg = new StringBuilder(16_000);
        svg.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(Width)}mm\" height=\"{N(Height)}mm\" viewBox=\"0 0 {N(Width)} {N(Height)}\" ")
           .Append("font-family=\"Inter, system-ui, sans-serif\" text-anchor=\"middle\" role=\"img\" ")
           .Append($"aria-label=\"{X(steps is null ? $"Sign for {storeName} with a QR code to pay" : $"Sign for {storeName} with a QR code. {steps}")}\" data-format=\"{design.Format}\" data-style=\"{design.Style}\">")
           .Append($"<rect width=\"{N(Width)}\" height=\"{N(Height)}\" fill=\"#ffffff\"/>");

        var tile = Tile(design, layout, storeName, url, isTest, steps);
        switch (design.Format)
        {
            case "card":
            {
                double x = (Width - layout.W) / 2, y = (Height - layout.H) / 2;
                Place(svg, tile, x, y);
                CutMarks(svg, x, y, layout.W, layout.H);
                break;
            }
            case "tent":
            {
                double x = (Width - layout.W) / 2, y = (Height - 2 * layout.H) / 2;
                // The top face is upside down, so both read upright once the sheet is folded over the middle line.
                svg.Append($"<g data-face=\"back\" transform=\"rotate(180 {N(Width / 2)} {N(y + layout.H / 2)})\">");
                Place(svg, tile, x, y);
                svg.Append("</g>");
                Place(svg, tile, x, y + layout.H);
                CutMarks(svg, x, y, layout.W, 2 * layout.H);
                svg.Append($"<line data-fold=\"\" x1=\"{N(x - 8)}\" y1=\"{N(y + layout.H)}\" x2=\"{N(x + layout.W + 8)}\" y2=\"{N(y + layout.H)}\" stroke=\"#000000\" stroke-width=\"0.25\" stroke-dasharray=\"3 2\"/>");
                break;
            }
            case "stickers":
            {
                double left = (Width - 3 * layout.W) / 2, top = (Height - 4 * layout.H) / 2;
                for (var row = 0; row < 4; row++)
                    for (var column = 0; column < 3; column++)
                    {
                        double x = left + column * layout.W, y = top + row * layout.H;
                        Place(svg, tile, x, y);
                        svg.Append($"<rect data-cut=\"\" x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(layout.W)}\" height=\"{N(layout.H)}\" fill=\"none\" stroke=\"#999999\" stroke-width=\"0.2\" stroke-dasharray=\"2 1.5\"/>");
                    }
                break;
            }
            default:
                Place(svg, tile, 0, 0);
                break;
        }
        return svg.Append("</svg>").ToString();
    }

    private static void Place(StringBuilder svg, string tile, double x, double y) =>
        svg.Append($"<g data-sign=\"\" transform=\"translate({N(x)} {N(y)})\">").Append(tile).Append("</g>");

    private static string Tile(StorefrontDesign design, Layout l, string storeName, string url, bool isTest, string? steps)
    {
        var svg = new StringBuilder(8_000);
        var sticker = design.Format == "stickers";
        var bold = design.Style == "bold";
        var saver = design.Style == "ink-saver";
        var pad = l.W * 0.04;
        var onAccent = Luminance(design.Accent) < 0.4 ? "#ffffff" : "#000000";
        // A pale accent can't be read as text on white.
        var accentText = !saver && Luminance(design.Accent) < 0.4 ? design.Accent : "#000000";
        var nameFill = bold ? onAccent : "#000000";
        var headFill = bold ? onAccent : accentText;

        if (bold)
            svg.Append($"<rect data-accent=\"\" width=\"{N(l.W)}\" height=\"{N(l.Header)}\" fill=\"{design.Accent}\"/>");
        else
            svg.Append($"<rect data-accent=\"\" x=\"{N(pad)}\" y=\"{N(l.Header - 0.6)}\" width=\"{N(l.W - 2 * pad)}\" height=\"{N(sticker ? 0.35 : 0.8)}\" fill=\"{(saver ? "#000000" : design.Accent)}\"/>");

        var top = 0d;
        if (isTest)
        {
            top = l.Header * 0.2;
            svg.Append($"<rect width=\"{N(l.W)}\" height=\"{N(top)}\" fill=\"#000000\"/>")
               .Append(Text(l.W / 2, top * 0.76, "TEST – do not pay", top * 0.7, l.W - 2 * pad, 800, "#ffffff"));
        }

        var nameWidth = l.W - 2 * pad;
        if (design.Logo is { } logo)
        {
            var size = Math.Min(l.Header - top - 2 * pad * 0.6, l.W * 0.16);
            var y = top + (l.Header - top - size) / 2;
            if (bold) svg.Append($"<rect x=\"{N(pad)}\" y=\"{N(y)}\" width=\"{N(size)}\" height=\"{N(size)}\" rx=\"{N(size * 0.1)}\" fill=\"#ffffff\"/>");
            svg.Append($"<image data-logo=\"\" x=\"{N(pad + size * 0.05)}\" y=\"{N(y + size * 0.05)}\" width=\"{N(size * 0.9)}\" height=\"{N(size * 0.9)}\" preserveAspectRatio=\"xMidYMid meet\" href=\"{logo}\"/>");
            nameWidth = l.W - 2 * (size + 2 * pad);
        }
        svg.Append(Text(l.W / 2, l.Header * 0.55, storeName, l.Name, nameWidth, 800, nameFill))
           .Append(Text(l.W / 2, l.Header * 0.85, design.Headline, l.Head, nameWidth, 600, headFill));

        var framed = design.Border != "none";
        var total = QrCode(svg, url, l, framed ? Framed : 1, design.QrLogo switch
        {
            "none" => null,
            "mine" when design.Logo is { } own => own,
            _ => "/digibyte-logo.svg",
        });
        var footer = l.Header + total;
        var room = l.H - footer;
        var width = l.W - 2 * pad;
        if (sticker)
        {
            svg.Append(Text(l.W / 2, footer + room * 0.62, steps ?? "Scan to pay with DigiByte", l.Small, width, 600, "#000000"));
        }
        else
        {
            svg.Append(Text(l.W / 2, footer + room * 0.27, steps ?? "Scan  →  Enter the amount  →  Pay", l.Small * 1.05, width, 700, "#000000"));
            var lines = Wrap(design.Message, width, l.Small);
            for (var i = 0; i < lines.Count; i++)
                svg.Append(Text(l.W / 2, footer + room * 0.27 + l.Small * 1.35 * (i + 1), lines[i], l.Small, width, 400, "#000000"));

            var baseline = l.H - l.Small * 0.6;
            if (saver)
                svg.Append(Text(l.W / 2, baseline, "DigiByte", l.Small, width, 700, "#000000"));
            else
                svg.Append($"<image x=\"{N(l.W / 2 - l.Small * 3.6)}\" y=\"{N(baseline - l.Small * 1.05)}\" width=\"{N(l.Small * 1.4)}\" height=\"{N(l.Small * 1.4)}\" href=\"/digibyte-logo.svg\"/>")
                   .Append(Text(l.W / 2 + l.Small * 0.8, baseline, "DigiByte", l.Small, width, 700, "#000000"));
        }
        if (bold)
            svg.Append($"<rect x=\"0\" y=\"{N(l.H - 1.2)}\" width=\"{N(l.W)}\" height=\"1.2\" fill=\"{design.Accent}\"/>");
        if (!framed) return svg.ToString();
        var margin = (1 - Framed) / 2;
        return $"<g transform=\"translate({N(l.W * margin)} {N(l.H * margin)}) scale({N(Framed)})\">{svg}</g>"
            + Border(design.Border, l, saver ? "#000000" : design.Accent);
    }

    /// <summary>A frame in the margin the shrunk contents leave; its sizes follow the sign's width.</summary>
    private static string Border(string border, Layout l, string colour)
    {
        double inset = l.W * 0.015, line = l.W * 0.008;

        string Box(double at, double stroke, double radius = 0) =>
            $"<rect x=\"{N(at)}\" y=\"{N(at)}\" width=\"{N(l.W - 2 * at)}\" height=\"{N(l.H - 2 * at)}\" rx=\"{N(radius)}\" fill=\"none\" stroke=\"{colour}\" stroke-width=\"{N(stroke)}\"/>";

        string Corners()
        {
            double arm = l.W * 0.14, right = l.W - inset - line, bottom = l.H - inset - line, start = inset + line;
            return $"<path fill=\"none\" stroke=\"{colour}\" stroke-width=\"{N(2 * line)}\" d=\""
                + $"M{N(start)} {N(start + arm)}v{N(-arm)}h{N(arm)}"
                + $"M{N(right - arm)} {N(start)}h{N(arm)}v{N(arm)}"
                + $"M{N(right)} {N(bottom - arm)}v{N(arm)}h{N(-arm)}"
                + $"M{N(start + arm)} {N(bottom)}h{N(-arm)}v{N(-arm)}\"/>";
        }

        var drawn = border switch
        {
            "rounded" => Box(inset, line * 1.6, l.W * 0.06),
            "double" => Box(inset, line) + Box(inset + line * 1.6, line * 0.4),
            "corners" => Corners(),
            _ => Box(inset, line),
        };
        return $"<g data-border=\"{border}\">{drawn}</g>";
    }

    /// <summary>The code as black squares on white, under the header. Returns its height with the quiet zone.</summary>
    private static double QrCode(StringBuilder svg, string url, Layout l, double scale, string? centre)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.H);
        var matrix = data.ModuleMatrix;
        var count = matrix.Count;
        var module = l.Code / (count - 2 * QuietModules);
        var total = module * count;
        var x = (l.W - total) / 2;

        var path = new StringBuilder();
        for (var row = 0; row < count; row++)
            for (var column = 0; column < count; column++)
            {
                if (!matrix[row][column]) continue;
                var run = 1;
                while (column + run < count && matrix[row][column + run]) run++;
                path.Append($"M{N(column * module)} {N(row * module)}h{N(run * module)}v{N(module)}h-{N(run * module)}z");
                column += run - 1;
            }

        // Always black on white, whatever the style and accent: this is what the phone reads.
        svg.Append($"<g data-qr=\"\" data-url=\"{X(url)}\" data-code-width=\"{N(l.Code * scale)}\" transform=\"translate({N(x)} {N(l.Header)})\">")
           .Append($"<rect width=\"{N(total)}\" height=\"{N(total)}\" fill=\"#ffffff\"/>")
           .Append($"<path fill=\"#000000\" shape-rendering=\"crispEdges\" d=\"{path}\"/>");
        if (centre is not null) CentreLogo(svg, centre, count, module);
        svg.Append("</g>");
        return total;
    }

    /// <summary>
    /// A logo on a white plate over the middle of the code. Level H rebuilds up to 30% of a code; the plate is at most
    /// 22% of its width, about 5% of its area, and covers whole modules.
    /// </summary>
    private static void CentreLogo(StringBuilder svg, string href, int count, double module)
    {
        var modules = (int)((count - 2 * QuietModules) * 0.22);
        if (modules % 2 == 0) modules--; // a code is an odd number of modules wide, so an odd plate lines up with them
        var side = modules * module;
        var at = (count * module - side) / 2;
        svg.Append($"<rect data-qr-plate=\"\" x=\"{N(at)}\" y=\"{N(at)}\" width=\"{N(side)}\" height=\"{N(side)}\" fill=\"#ffffff\"/>")
           .Append($"<image data-qr-logo=\"\" x=\"{N(at + module / 2)}\" y=\"{N(at + module / 2)}\" width=\"{N(side - module)}\" height=\"{N(side - module)}\" preserveAspectRatio=\"xMidYMid meet\" href=\"{href}\"/>");
    }

    // SVG has no line wrapping or shrink-to-fit, so widths are estimated: about half the size per Latin letter.
    private static double Estimate(string text, double size, int weight) =>
        text.Sum(c => c >= 0x2E80 ? 1.0 : weight >= 600 ? 0.6 : 0.55) * size;

    private static string Text(double x, double y, string text, double size, double maxWidth, int weight, string fill)
    {
        if (Estimate(text, size, weight) > maxWidth)
            size = Math.Max(size * 0.6, size * maxWidth / Estimate(text, size, weight));
        // Still too long at the smallest size: squeeze it, so nothing runs over the QR code or off the sign.
        var squeeze = Estimate(text, size, weight) > maxWidth ? $" textLength=\"{N(maxWidth)}\" lengthAdjust=\"spacingAndGlyphs\"" : "";
        return $"<text x=\"{N(x)}\" y=\"{N(y)}\" font-size=\"{N(size)}\" font-weight=\"{weight}\" fill=\"{fill}\"{squeeze}>{X(text)}</text>";
    }

    /// <summary>At most two lines, broken between words.</summary>
    private static List<string> Wrap(string text, double maxWidth, double size)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        var first = words[0];
        var next = 1;
        while (next < words.Length && Estimate($"{first} {words[next]}", size, 400) <= maxWidth) first = $"{first} {words[next++]}";
        return next == words.Length ? [first] : [first, string.Join(' ', words[next..])];
    }

    private static void CutMarks(StringBuilder svg, double x, double y, double w, double h)
    {
        foreach (var (cx, dx) in new[] { (x, -1), (x + w, 1) })
            foreach (var (cy, dy) in new[] { (y, -1), (y + h, 1) })
                svg.Append($"<path data-cut=\"\" d=\"M{N(cx + dx * 1.5)} {N(cy)}h{N(dx * 5)}M{N(cx)} {N(cy + dy * 1.5)}v{N(Math.Min(5, dy < 0 ? y - 1.5 : Height - y - h - 1.5) * dy)}\" stroke=\"#000000\" stroke-width=\"0.2\" fill=\"none\"/>");
    }

    /// <summary>Relative luminance of #rrggbb (WCAG).</summary>
    private static double Luminance(string hex)
    {
        double Channel(int at)
        {
            var c = Convert.ToInt32(hex.Substring(at, 2), 16) / 255d;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }

    private static string N(double value) => Math.Round(value, 3).ToString(CultureInfo.InvariantCulture);

    /// <summary>Escapes text for XML and drops characters XML can't hold (merchant text comes in as typed).</summary>
    private static string X(string text)
    {
        var clean = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { clean.Append(c).Append(text[++i]); continue; }
            if (char.IsControl(c) || char.IsSurrogate(c) || c is '\uFFFE' or '\uFFFF') continue;
            clean.Append(c);
        }
        return System.Security.SecurityElement.Escape(clean.ToString()) ?? "";
    }
}
