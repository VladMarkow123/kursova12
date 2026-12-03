using System.Globalization;
using System.Text;

namespace Khronika.Domain.Text;

/// <summary>
/// Нормалізація українського тексту для класичних методів (TF-IDF, MinHash, c-TF-IDF).
/// Легкий стемінг — обрізання до 6 символів: грубо, але стабільно для флексійної мови
/// («Харкова», «Харкові», «Харків» → «харків»/«харков» групуються в межах однієї основи).
/// </summary>
public static class TextNormalizer
{
    public const int StemLength = 6;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        // службові
        "і","й","та","а","але","або","чи","що","як","це","цей","ця","ці","той","та","ті","там","тут","де","коли","бо",
        "в","у","на","до","з","із","зі","за","по","під","над","про","для","від","без","між","через","після","перед","біля",
        "не","ні","так","вже","ще","лише","тільки","також","теж","його","її","їх","він","вона","вони","воно","ми","ви","я",
        "був","була","було","були","буде","будуть","є","бути","має","мають","можуть","може","свій","своє","свої","який","яка","яке","які",
        "один","одна","два","дві","три","кілька","понад","близько","майже","біля","щодо","саме","дуже","більше","менше","усі","всі","весь",
        // новинні кліше
        "заявив","заявила","заявили","повідомив","повідомила","повідомили","повідомляє","зазначив","зазначила","розповів","розповіла",
        "сказав","сказала","каже","кажуть","йдеться","відомо","стало","став","стала","сьогодні","вчора","завтра","нині","наразі",
        "новини","новина","фото","відео","оновлено","джерело","інформація","інформацією","даними","словами",
    };

    /// <summary>Нижній регістр, уніфіковані апострофи, лише літери/цифри/пробіли.</summary>
    public static string Normalize(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var raw in text.ToLower(CultureInfo.GetCultureInfo("uk-UA")))
        {
            var ch = raw is '’' or 'ʼ' or '`' or '\'' ? '\'' : raw;
            sb.Append(char.IsLetterOrDigit(ch) || ch == '\'' ? ch : ' ');
        }
        return sb.ToString();
    }

    /// <summary>Усі слова без стоп-слів (без стемінгу) — для шинглів MinHash.</summary>
    public static IReadOnlyList<string> Words(string text) =>
        Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(w => w.Trim('\''))
            .Where(w => w.Length > 0)
            .ToList();

    /// <summary>Значущі терміни зі стемінгом — для TF-IDF і ключових слів.</summary>
    public static IReadOnlyList<string> Terms(string text) =>
        Words(text)
            .Where(w => !StopWords.Contains(w) && (w.Length >= 3 || w.All(char.IsDigit)))
            .Select(Stem)
            .ToList();

    public static string Stem(string word) => word.Length > StemLength ? word[..StemLength] : word;

    public static bool IsStopWord(string word) => StopWords.Contains(word.ToLowerInvariant());

    /// <summary>Числа в тексті («5», «41,8», «2027») — ознака для класифікатора пар.</summary>
    public static IReadOnlySet<string> Numbers(string text)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        var sb = new StringBuilder();
        foreach (var ch in text + " ")
        {
            if (char.IsDigit(ch) || ((ch == ',' || ch == '.') && sb.Length > 0)) { sb.Append(ch); continue; }
            if (sb.Length > 0)
            {
                var n = sb.ToString().TrimEnd(',', '.').Replace(',', '.');
                if (n.Length > 0) set.Add(n);
                sb.Clear();
            }
        }
        return set;
    }
}
