namespace Khronika.Domain;

public enum TrendStatus { Stable, New, Rising, Peak, Fading, Revived }

public sealed record TrendState(TrendStatus Status, double Velocity, double ZScore, int Last6h, int Total);

/// <summary>
/// Визначення тренду з погодинного ряду (чиста функція, див. docs/04 §4.6).
/// hourly[i] — зважена кількість публікацій у годину i; останній елемент — поточна година.
/// </summary>
public static class TrendDetector
{
    public const double RisingVelocity = 1.5;
    public const double RisingZ = 2.0;
    public const double FadingVelocity = 0.5;
    public const int NewTopicMaxAgeHours = 12;
    public const int RevivalQuietHours = 48;

    public static TrendState Detect(IReadOnlyList<double> hourly, int topicAgeHours)
    {
        var n = hourly.Count;
        var last6 = Sum(hourly, n - 6, n);
        var prev24 = Sum(hourly, n - 30, n - 6);
        var total = Sum(hourly, 0, n);

        var velocity = (last6 / 6.0) / Math.Max(0.25, prev24 / 24.0);

        // Робастна норма: медіана і MAD 6-годинних вікон за всю історію, крім останнього.
        var windows = new List<double>();
        for (var end = 6; end <= n - 6; end += 6) windows.Add(Sum(hourly, end - 6, end));
        var median = Median(windows);
        var mad = Median(windows.Select(w => Math.Abs(w - median)).ToList());
        var sigma = Math.Max(1.0, 1.4826 * mad);
        var z = (last6 - median) / sigma;

        var status = Classify(hourly, topicAgeHours, velocity, z, last6);
        return new TrendState(status, Math.Round(velocity, 2), Math.Round(z, 2), (int)Math.Round(last6), (int)Math.Round(total));
    }

    private static TrendStatus Classify(IReadOnlyList<double> hourly, int ageHours, double velocity, double z, double last6)
    {
        var n = hourly.Count;
        if (ageHours < NewTopicMaxAgeHours && last6 > 0) return TrendStatus.New;

        var rising = velocity >= RisingVelocity && z >= RisingZ;
        if (rising)
        {
            // Повернення: перед поточним сплеском було ≥ 48 год тиші, а ще раніше — активність.
            var quietStart = n - 6 - RevivalQuietHours;
            var wasQuiet = quietStart > 0 && Sum(hourly, quietStart, n - 6) == 0;
            var hadEarlier = quietStart > 0 && Sum(hourly, 0, quietStart) > 0;
            return wasQuiet && hadEarlier ? TrendStatus.Revived : TrendStatus.Rising;
        }

        // Пік: максимум останніх 24 год припав на 3–9 год тому, і зараз уже менше.
        if (n >= 24 && last6 > 0)
        {
            var lastDay = hourly.Skip(n - 24).ToList();
            var peakIdx = lastDay.IndexOf(lastDay.Max());
            var hoursAgo = 23 - peakIdx;
            if (hoursAgo is >= 3 and <= 9 && lastDay[^1] < lastDay[peakIdx] && velocity >= 1.0) return TrendStatus.Peak;
        }

        return velocity <= FadingVelocity ? TrendStatus.Fading : TrendStatus.Stable;
    }

    private static double Sum(IReadOnlyList<double> xs, int from, int to)
    {
        double s = 0;
        for (var i = Math.Max(0, from); i < Math.Min(xs.Count, to); i++) s += xs[i];
        return s;
    }

    private static double Median(IReadOnlyList<double> xs)
    {
        if (xs.Count == 0) return 0;
        var sorted = xs.Order().ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }
}
