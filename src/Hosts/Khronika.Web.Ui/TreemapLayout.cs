namespace Khronika.Web.Ui;

public readonly record struct Rect(double X, double Y, double W, double H)
{
    public double Area => W * H;
    public Rect Inset(double d) => new(X + d, Y + d, Math.Max(0, W - 2 * d), Math.Max(0, H - 2 * d));
}

/// <summary>
/// Squarified treemap (Bruls, Huizing, van Wijk, 2000): прямокутники з відношенням сторін, близьким до 1,
/// площа пропорційна значенню. Порядок вхідних значень зберігається (мають бути відсортовані за спаданням).
/// </summary>
public static class TreemapLayout
{
    public static IReadOnlyList<Rect> Squarify(IReadOnlyList<double> values, Rect bounds)
    {
        var result = new Rect[values.Count];
        var total = values.Sum();
        if (values.Count == 0 || total <= 0 || bounds.Area <= 0) return result;

        var scale = bounds.Area / total;
        var areas = values.Select(v => v * scale).ToArray();
        var free = bounds;
        var start = 0;

        while (start < areas.Length)
        {
            var side = Math.Min(free.W, free.H);
            var end = start + 1;
            var worst = Worst(areas, start, end, side);
            while (end < areas.Length)
            {
                var next = Worst(areas, start, end + 1, side);
                if (next > worst) break;
                worst = next;
                end++;
            }
            free = LayoutRow(areas, start, end, free, result);
            start = end;
        }
        return result;
    }

    private static double Worst(double[] areas, int from, int to, double side)
    {
        double sum = 0, max = double.MinValue, min = double.MaxValue;
        for (var i = from; i < to; i++) { sum += areas[i]; max = Math.Max(max, areas[i]); min = Math.Min(min, areas[i]); }
        if (sum <= 0 || min <= 0) return double.MaxValue;
        var s2 = side * side;
        return Math.Max(s2 * max / (sum * sum), sum * sum / (s2 * min));
    }

    private static Rect LayoutRow(double[] areas, int from, int to, Rect free, Rect[] result)
    {
        var sum = 0.0;
        for (var i = from; i < to; i++) sum += areas[i];

        if (free.W >= free.H)
        {
            // стовпчик ліворуч
            var w = sum / free.H;
            var y = free.Y;
            for (var i = from; i < to; i++)
            {
                var h = areas[i] / w;
                result[i] = new Rect(free.X, y, w, h);
                y += h;
            }
            return new Rect(free.X + w, free.Y, Math.Max(0, free.W - w), free.H);
        }
        else
        {
            // рядок зверху
            var h = sum / free.W;
            var x = free.X;
            for (var i = from; i < to; i++)
            {
                var w = areas[i] / h;
                result[i] = new Rect(x, free.Y, w, h);
                x += w;
            }
            return new Rect(free.X, free.Y + h, free.W, Math.Max(0, free.H - h));
        }
    }

    /// <summary>Обрізати підпис до ширини (оцінка ~0.56 em на символ).</summary>
    public static string Fit(string text, double width, double fontSize)
    {
        var max = (int)Math.Floor(width / (fontSize * 0.56));
        if (max <= 1) return "";
        if (text.Length <= max) return text;
        var cut = text.LastIndexOf(' ', Math.Max(0, max - 1));
        return (cut > max / 2 ? text[..cut] : text[..(max - 1)]).TrimEnd(',', ':', ' ') + "…";
    }

    /// <summary>Розбити підпис на рядки під ширину (до maxLines).</summary>
    public static IReadOnlyList<string> Wrap(string text, double width, double fontSize, int maxLines)
    {
        var max = (int)Math.Floor(width / (fontSize * 0.56));
        if (max <= 3) return [];
        var lines = new List<string>();
        var current = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = current.Length == 0 ? word : current + " " + word;
            if (candidate.Length <= max) { current = candidate; continue; }
            if (current.Length > 0) lines.Add(current);
            current = word;
            if (lines.Count == maxLines) break;
        }
        if (lines.Count < maxLines && current.Length > 0) lines.Add(current);
        if (lines.Count > maxLines) lines = lines.Take(maxLines).ToList();
        var consumed = string.Join(' ', lines).Length;
        if (consumed < text.Length && lines.Count > 0) lines[^1] = Fit(lines[^1] + " …", width, fontSize).TrimEnd('…', ' ') + "…";
        return lines.Select(l => l.Length > max ? Fit(l, width, fontSize) : l).ToList();
    }
}
