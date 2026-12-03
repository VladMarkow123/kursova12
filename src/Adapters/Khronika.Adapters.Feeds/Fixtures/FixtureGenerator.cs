using Khronika.Application.Evaluation;
using Khronika.Domain;

namespace Khronika.Adapters.Feeds.Fixtures;

public sealed record FixtureDataset(DateTimeOffset Now, IReadOnlyList<Source> Sources, IReadOnlyList<Article> Articles, IReadOnlyList<GoldLabel> Gold);

/// <summary>
/// Генератор детермінованих тестових даних із відомою істиною (події, теми).
/// Різні seed дають різні комбінації джерел, формулювань, часу і передруків
/// (seed 1 — «train» для навчання B3, seed 2 — «test» для звітних метрик).
/// </summary>
public static class FixtureGenerator
{
    /// <summary>Опорний «зараз» для фікстур: 23.10.2026 18:00 за Києвом.</summary>
    public static readonly DateTimeOffset DefaultNow = new(2026, 10, 23, 18, 0, 0, TimeSpan.FromHours(3));

    private static readonly string[] Prefixes = ["", "", "", "", "", "", "Терміново: ", "Оновлено: ", "Офіційно: "];

    public static FixtureDataset Generate(int seed = 2, DateTimeOffset? now = null, double timeShiftHours = 0)
    {
        var rng = new Random(seed);
        var at = now ?? DefaultNow;
        var articles = new List<Article>();
        var gold = new List<GoldLabel>();
        var sources = FixtureCatalog.Sources;

        foreach (var ev in FixtureCatalog.Events)
        {
            var start = at.AddHours(-ev.StartHoursAgo - timeShiftHours + Jitter(rng, 0.5));
            var times = Enumerable.Range(0, ev.Articles)
                .Select(i => i == 0 ? 0 : ev.SpreadHours * Math.Pow(rng.NextDouble(), 1.4))
                .Order()
                .Select(h => Clamp(start.AddHours(h), at))
                .ToList();

            var chosen = PickSources(rng, ev.Topic, ev.Articles);
            var titleOffset = rng.Next(ev.Titles.Length);
            var eventArticles = new List<Article>();
            for (var i = 0; i < ev.Articles; i++)
            {
                var source = chosen[i];
                Article article;
                if (i > 0 && rng.NextDouble() < 0.22)
                {
                    // передрук раніше опублікованої статті іншим джерелом
                    var original = eventArticles[rng.Next(eventArticles.Count)];
                    article = Make(seed, ev.Key, i, source, Prefixes[rng.Next(Prefixes.Length)] + Strip(original.Title), original.Lead,
                        Clamp(original.PublishedAt.AddMinutes(10 + rng.Next(110)), at));
                }
                else
                {
                    var title = Prefixes[rng.Next(Prefixes.Length)] + ev.Titles[(i + titleOffset) % ev.Titles.Length];
                    var lead = ev.Leads[rng.Next(ev.Leads.Length)];
                    if (rng.NextDouble() < 0.35) lead += $" Деталі — у матеріалі «{source.Name}».";
                    article = Make(seed, ev.Key, i, source, title, lead, times[i]);
                }
                if (rng.NextDouble() < 0.7) article = WithImage(article, ev.Topic);
                eventArticles.Add(article);
                gold.Add(new GoldLabel(article.Id, ev.Key, TopicKey(ev.Topic, ev.Subtopic), ev.Subtopic is null ? null : ev.Topic));
            }
            articles.AddRange(eventArticles);
        }

        foreach (var (key, hoursAgo, title, lead) in FixtureCatalog.Singles)
        {
            var source = sources[rng.Next(sources.Count)];
            var a = Make(seed, key, 0, source, title, lead, Clamp(at.AddHours(-hoursAgo - timeShiftHours + Jitter(rng, 1)), at));
            articles.Add(a);
            gold.Add(new GoldLabel(a.Id, key, "single/" + key, null));
        }

        return new FixtureDataset(at, sources, articles.OrderBy(a => a.PublishedAt).ToList(), gold);
    }

    public static string TopicKey(string topic, string? subtopic) => subtopic is null ? topic : $"{topic}/{subtopic}";

    private static List<Source> PickSources(Random rng, string topic, int count)
    {
        var all = FixtureCatalog.Sources;
        var preferred = FixtureCatalog.TopicAffinity.GetValueOrDefault(topic) ?? [];
        var order = preferred.Select(id => all.First(s => s.Id == id)).OrderBy(_ => rng.Next())
            .Concat(all.Where(s => !preferred.Contains(s.Id)).OrderBy(_ => rng.Next()))
            .ToList();
        // перша стаття частіше від профільного джерела; далі — різні джерела, з повтором якщо статей більше
        return Enumerable.Range(0, count).Select(i => order[i % order.Count]).ToList();
    }

    private static Article Make(int seed, string key, int i, Source source, string title, string lead, DateTimeOffset at) => new()
    {
        Id = $"fx{seed}-{key}-{i:D2}",
        SourceId = source.Id,
        Url = $"{source.SiteUrl}/news/{seed}/{key}-{i:D2}",
        Title = title,
        Lead = lead,
        PublishedAt = at,
        FetchedAt = at.AddMinutes(3),
    };

    /// <summary>Локальна обкладинка-заглушка теми (wwwroot/fixtures/*.svg) — справжніх фото у вигаданих новин немає.</summary>
    private static Article WithImage(Article a, string topic) => new()
    {
        Id = a.Id, SourceId = a.SourceId, Url = a.Url, Title = a.Title, Lead = a.Lead,
        PublishedAt = a.PublishedAt, FetchedAt = a.FetchedAt, ImageUrl = $"fixtures/{topic}.svg",
    };

    private static string Strip(string title)
    {
        foreach (var p in Prefixes.Where(p => p.Length > 0))
            if (title.StartsWith(p, StringComparison.Ordinal)) return title[p.Length..];
        return title;
    }

    private static double Jitter(Random rng, double hours) => (rng.NextDouble() * 2 - 1) * hours;

    private static DateTimeOffset Clamp(DateTimeOffset t, DateTimeOffset now) => t > now.AddMinutes(-5) ? now.AddMinutes(-5) : t;
}
