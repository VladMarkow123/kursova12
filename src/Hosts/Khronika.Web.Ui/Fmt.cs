using System.Globalization;
using Khronika.Domain;

namespace Khronika.Web.Ui;

/// <summary>Форматування для інтерфейсу (uk-UA): числа, дати, відносний час, множина.</summary>
public static class Fmt
{
    public static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");

    public static string N(int n) => n.ToString("N0", Uk);
    public static string N(double n, int digits = 2) => n.ToString("N" + digits, Uk);
    public static string Pct(double fraction) => (fraction * 100).ToString("0", Uk) + "%";

    /// <summary>Київський час з переходом на літній/зимовий (UTC+3 влітку, UTC+2 взимку).</summary>
    public static readonly TimeZoneInfo Kyiv = ResolveKyiv();

    public static DateTimeOffset Local(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, Kyiv);

    public static string Time(DateTimeOffset t) => Local(t).ToString("HH:mm", Uk);
    public static string DayTime(DateTimeOffset t) => Local(t).ToString("dd.MM, HH:mm", Uk);
    public static string Date(DateTimeOffset t) => Local(t).ToString("d MMMM", Uk);

    private static TimeZoneInfo ResolveKyiv()
    {
        // "Europe/Kyiv" є лише в новіших tzdata; "FLE Standard Time" — ідентифікатор Windows без ICU.
        foreach (var id in new[] { "Europe/Kyiv", "Europe/Kiev", "FLE Standard Time" })
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz)) return tz;
        return TimeZoneInfo.Utc;
    }

    /// <summary>«щойно», «12 хв тому», «3 год тому», «2 дні тому» відносно «зараз» знімка.</summary>
    public static string Ago(DateTimeOffset t, DateTimeOffset now)
    {
        var d = now - t;
        if (d.TotalMinutes < 1) return "щойно";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} хв тому";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours} год тому";
        var days = (int)d.TotalDays;
        return $"{days} {Plural(days, "день", "дні", "днів")} тому";
    }

    public static string Delay(double minutes) => minutes switch
    {
        < 1 => "одночасно",
        < 60 => $"+{minutes:0} хв",
        _ => $"+{(int)(minutes / 60)} год {(int)(minutes % 60):00} хв",
    };

    public static string Plural(int n, string one, string few, string many)
    {
        var m10 = Math.Abs(n) % 10;
        var m100 = Math.Abs(n) % 100;
        if (m10 == 1 && m100 != 11) return one;
        if (m10 is >= 2 and <= 4 && m100 is < 12 or > 14) return few;
        return many;
    }

    public static string Publications(int n) => $"{N(n)} {Plural(n, "публікація", "публікації", "публікацій")}";
    public static string Sources(int n) => $"{N(n)} {Plural(n, "джерело", "джерела", "джерел")}";
    public static string Events(int n) => $"{N(n)} {Plural(n, "подія", "події", "подій")}";

    public static string TrendLabel(TrendStatus s) => s switch
    {
        TrendStatus.New => "Нова",
        TrendStatus.Rising => "Росте",
        TrendStatus.Peak => "Пік",
        TrendStatus.Fading => "Згасає",
        TrendStatus.Revived => "Повернулась",
        _ => "Стабільно",
    };

    public static string Velocity(double v) => v switch
    {
        >= 3 => $"×{v:0}",
        >= 1 => $"+{(v - 1) * 100:0}%",
        _ => $"−{(1 - v) * 100:0}%",
    };

    public static string Sentiment(double s) => s switch
    {
        > 0.15 => "позитивна",
        < -0.15 => "негативна",
        _ => "нейтральна",
    };

    public static string Entity(EntityType t) => t switch
    {
        EntityType.Person => "Особа",
        EntityType.Organization => "Організація",
        EntityType.Location => "Місце",
        _ => "Інше",
    };
}
