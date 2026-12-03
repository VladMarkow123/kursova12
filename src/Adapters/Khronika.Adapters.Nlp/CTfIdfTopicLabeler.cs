using Khronika.Application.Ports;
using Khronika.Domain;
using Khronika.Domain.Text;

namespace Khronika.Adapters.Nlp;

/// <summary>
/// Назва теми (docs/04 §4.6): c-TF-IDF ключові слова + репрезентативний заголовок,
/// що найкраще покриває ключові слова; скорочення до ~70 символів по межі слова.
/// </summary>
public sealed class CTfIdfTopicLabeler : ITopicLabeler
{
    public const int MaxTitleLength = 70;
    public const int KeywordCount = 5;

    public TopicLabel Label(IReadOnlyList<Article> members, IReadOnlyList<Article> background, IReadOnlyList<EntityMention> entities)
    {
        if (members.Count == 0) return new TopicLabel("Без назви", []);

        var df = DocumentFrequencies(background);

        // Один прохід по статтях теми: частота терміна (tf), у скількох статтях він є (docs), поверхневі форми.
        var tf = new Dictionary<string, int>(StringComparer.Ordinal);
        var docs = new Dictionary<string, int>(StringComparer.Ordinal);
        var surface = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        foreach (var doc in members)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var word in TextNormalizer.Words(doc.AnalysisText))
            {
                if (TextNormalizer.IsStopWord(word) || (word.Length < 3 && !word.All(char.IsDigit))) continue;
                var stem = TextNormalizer.Stem(word);
                tf[stem] = tf.GetValueOrDefault(stem) + 1;
                if (seen.Add(stem)) docs[stem] = docs.GetValueOrDefault(stem) + 1;
                if (!surface.TryGetValue(stem, out var s)) surface[stem] = s = new Dictionary<string, int>(StringComparer.Ordinal);
                s[word] = s.GetValueOrDefault(word) + 1;
            }
        }

        var total = Math.Max(1, tf.Values.Sum());
        var n = Math.Max(1, background.Count);
        var scored = tf
            .Where(kv => !kv.Key.All(char.IsDigit))
            // термін має зустрічатися хоча б у двох статтях теми (або тема з однієї статті)
            .Where(kv => members.Count == 1 || docs[kv.Key] >= 2)
            .Select(kv => (stem: kv.Key, score: (double)kv.Value / total * Math.Log(1 + (double)n / df.GetValueOrDefault(kv.Key, 1))))
            .OrderByDescending(x => x.score).ThenBy(x => x.stem, StringComparer.Ordinal)
            .ToList();

        var keywords = scored.Take(KeywordCount)
            .Select(x => surface[x.stem].OrderByDescending(s => s.Value).ThenBy(s => s.Key.Length).First().Key)
            .ToList();
        var weights = scored.Take(12).ToDictionary(x => x.stem, x => x.score);

        var best = members
            .Select(m => (m, cover: TextNormalizer.Terms(m.Title).Distinct().Sum(t => weights.GetValueOrDefault(t))
                                   / Math.Sqrt(Math.Max(4, m.Title.Length / 6.0))))
            .OrderByDescending(x => x.cover).ThenBy(x => x.m.PublishedAt)
            .First().m;

        return new TopicLabel(Shorten(StripServicePrefix(best.Title)), keywords);
    }

    private readonly object _sync = new();
    private (IReadOnlyList<Article> Background, Dictionary<string, int> Df)? _dfCache;

    /// <summary>Частоти документів фону кешуються, доки фон той самий (один прогін — тисячі тем).</summary>
    private Dictionary<string, int> DocumentFrequencies(IReadOnlyList<Article> background)
    {
        lock (_sync)
        {
            if (_dfCache is { } c && ReferenceEquals(c.Background, background)) return c.Df;
            var df = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var doc in background)
                foreach (var t in TextNormalizer.Terms(doc.AnalysisText).Distinct())
                    df[t] = df.GetValueOrDefault(t) + 1;
            _dfCache = (background, df);
            return df;
        }
    }

    private static readonly string[] ServicePrefixes =
        ["Терміново", "Оновлено", "Офіційно", "Важливо", "Ексклюзив", "Ексклюзивно", "Відео", "Фото", "Наживо", "Breaking"];

    /// <summary>«Терміново: …», «Оновлено: …» — службові позначки редакцій, а не зміст теми.</summary>
    public static string StripServicePrefix(string title)
    {
        var t = title.Trim();
        foreach (var p in ServicePrefixes)
            if (t.StartsWith(p, StringComparison.OrdinalIgnoreCase) && t.Length > p.Length + 2 && t[p.Length] is ':' or '.' or '!')
                return t[(p.Length + 1)..].TrimStart();
        return t;
    }

    public static string Shorten(string title)
    {
        title = title.Trim();
        if (title.Length <= MaxTitleLength) return title;
        var cut = title.LastIndexOf(' ', MaxTitleLength);
        return (cut > 30 ? title[..cut] : title[..MaxTitleLength]).TrimEnd(',', ':', ';', '—', '-', ' ') + "…";
    }
}
