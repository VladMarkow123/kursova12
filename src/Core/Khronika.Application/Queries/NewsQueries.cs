using Khronika.Application.Pipelines;
using Khronika.Application.Ports;
using Khronika.Domain;

namespace Khronika.Application.Queries;

/// <summary>Driving port для сторінок сайту: читання результатів активного (або вибраного) конвеєра.</summary>
public sealed class NewsQueries(AnalysisCoordinator coordinator, ComponentRegistry registry, IArticleStore store)
{
    private const int MaxTiles = 14;

    private async Task<(AnalysisSnapshot Snap, PipelineResult Result)?> LoadAsync(string? pipelineId, CancellationToken ct)
    {
        var snap = await coordinator.EnsureBuiltAsync(ct);
        var result = pipelineId is not null && snap.Results.TryGetValue(pipelineId, out var r) ? r : snap.Active;
        return result is null ? null : (snap, result);
    }

    // ── Огляд ────────────────────────────────────────────────────────────────
    public async Task<OverviewDto?> GetOverviewAsync(Period period, string? pipelineId, CancellationToken ct)
    {
        if (await LoadAsync(pipelineId, ct) is not var (snap, result)) return null;
        var from = result.Now - period.Span();

        var tiles = result.Topics
            .Select(t => (t, n: CountSince(t, from)))
            .Where(x => x.n > 0 && (!x.t.IsNoise || x.n >= 3))
            .OrderByDescending(x => x.n).ThenBy(x => x.t.Id, StringComparer.Ordinal)
            .Take(MaxTiles)
            .Select(x => new TopicTile(x.t.Id, x.t.Title, x.n, x.t.Trend.Status,
                x.t.Children.Select(c => (c, n: CountSince(c, from))).Where(c => c.n > 0)
                    .OrderByDescending(c => c.n)
                    .Select(c => new TopicTile(c.c.Id, c.c.Title, c.n, c.c.Trend.Status, [], ImageOf(c.c))).ToList(),
                ImageOf(x.t)))
            .ToList();

        var rising = result.Topics
            .Where(t => !t.IsNoise || t.ArticleCount >= 3)
            .Where(t => t.Trend.Status is TrendStatus.Rising or TrendStatus.New or TrendStatus.Revived)
            .OrderBy(t => t.Trend.Status == TrendStatus.Rising ? 0 : t.Trend.Status == TrendStatus.Revived ? 1 : 2)
            .ThenByDescending(t => t.Trend.Velocity)
            .Take(5)
            .Select(t => Summary(t, result))
            .ToList();

        var articles = snap.Corpus.Articles.Where(a => a.PublishedAt >= from).ToList();
        // Спершу події, про які пише ≥ 2 джерела (на реальних даних одиночні нотатки інакше заповнюють увесь список).
        var recent = result.Events.Where(e => e.LastSeenAt >= from).OrderByDescending(e => e.Origin.PublishedAt).ToList();
        var multi = recent.Where(e => e.SourceCount >= 2).ToList();
        var latest = (multi.Count >= 5 ? multi : recent)
            .Take(10)
            .Select(e => EventSummary(e, result, snap.Corpus))
            .ToList();

        return new OverviewDto(
            period, result.Now, articles.Count,
            snap.Corpus.Publications.Count(p => p.Origin.PublishedAt >= from),
            articles.Select(a => a.SourceId).Distinct().Count(),
            tiles, rising, result.Topics.Count(t => t.Trend.Status == TrendStatus.Fading && !t.IsNoise),
            latest, result.Definition.Name,
            DataSince(snap.Corpus));
    }

    public async Task<IReadOnlyList<TopicSummary>> GetTopicsAsync(Period period, string? pipelineId, CancellationToken ct)
    {
        if (await LoadAsync(pipelineId, ct) is not var (_, result)) return [];
        var from = result.Now - period.Span();
        return result.Topics
            .Where(t => CountSince(t, from) > 0 && (!t.IsNoise || t.ArticleCount >= 2))
            .Select(t => Summary(t, result))
            .ToList();
    }

    // ── Тема ─────────────────────────────────────────────────────────────────
    public async Task<TopicDetailsDto?> GetTopicAsync(string id, string? pipelineId, CancellationToken ct)
    {
        if (await LoadAsync(pipelineId, ct) is not var (snap, result)) return null;
        var topic = result.FindTopic(id);
        if (topic is null) return null;
        var corpus = snap.Corpus;

        var sources = topic.Events
            .SelectMany(e => e.Articles.Select(a => (a, first: e.Origin.Id == a.Id)))
            .GroupBy(x => x.a.SourceId)
            .Select(g => new SourceShare(g.Key, corpus.Source(g.Key).Name, g.Count(), g.Count(x => x.first),
                g.Average(x => corpus.Sentiment.GetValueOrDefault(x.a.Id))))
            .OrderByDescending(s => s.Articles).ThenBy(s => s.SourceName, StringComparer.Ordinal)
            .ToList();

        var representative = topic.Events.SelectMany(e => e.Publications)
            .MaxBy(p => VectorMath.Dot(result.PublicationVectors[p.Id], topic.Centroid))?.Origin;

        return new TopicDetailsDto(
            Summary(topic, result),
            topic.Hourly,
            result.Now - TimeSpan.FromHours(topic.Hourly.Length),
            topic.Children.OrderByDescending(c => c.ArticleCount).Select(c => Summary(c, result)).ToList(),
            topic.Events.OrderByDescending(e => e.Origin.PublishedAt).Select(e => EventSummary(e, result, corpus)).ToList(),
            sources,
            TopEntities(topic.Articles, corpus, 8),
            representative is null ? null : Dto(representative, corpus));
    }

    // ── Подія ────────────────────────────────────────────────────────────────
    public async Task<EventDetailsDto?> GetEventAsync(string id, string? pipelineId, CancellationToken ct)
    {
        if (await LoadAsync(pipelineId, ct) is not var (snap, result)) return null;
        var ev = result.Events.FirstOrDefault(e => e.Id == id);
        if (ev is null) return null;
        var corpus = snap.Corpus;
        var topic = FindTopicContaining(result, ev.Id);
        var parent = topic?.ParentId is { } pid ? result.FindTopic(pid) : null;
        var origin = ev.Origin;

        var pubs = ev.Publications.OrderBy(p => p.Origin.PublishedAt)
            .Select(p => new PublicationDto(Dto(p.Origin, corpus),
                p.Articles.Where(a => a.Id != p.Origin.Id).OrderBy(a => a.PublishedAt).Select(a => Dto(a, corpus)).ToList()))
            .ToList();

        // Шкала поширення: перша поява кожного джерела.
        var reprintIds = ev.Publications.SelectMany(p => p.Articles.Where(a => a.Id != p.Origin.Id)).Select(a => a.Id).ToHashSet();
        var propagation = ev.Articles
            .GroupBy(a => a.SourceId)
            .Select(g => g.MinBy(a => a.PublishedAt)!)
            .OrderBy(a => a.PublishedAt)
            .Select(a => new PropagationPoint(corpus.Source(a.SourceId).Name, a.PublishedAt,
                (a.PublishedAt - origin.PublishedAt).TotalMinutes, a.Id == origin.Id, reprintIds.Contains(a.Id)))
            .ToList();

        return new EventDetailsDto(
            ev.Id, origin.Title, origin.Lead, ev.FirstSeenAt, ev.LastSeenAt,
            topic?.Id, topic?.Title, parent?.Id, parent?.Title,
            corpus.Source(origin.SourceId).Name, pubs, propagation,
            TopEntities(ev.Articles, corpus, 10),
            ev.Articles.Average(a => corpus.Sentiment.GetValueOrDefault(a.Id)),
            ImageOf(ev));
    }

    // ── Джерела ──────────────────────────────────────────────────────────────
    public async Task<IReadOnlyList<SourceStatsDto>> GetSourcesAsync(string? pipelineId, CancellationToken ct)
    {
        var health = (await store.GetFeedHealthAsync(ct)).ToDictionary(h => h.SourceId);
        var sources = await store.GetSourcesAsync(ct);
        if (await LoadAsync(pipelineId, ct) is not var (snap, result))
            return sources.Select(s => Empty(s, health.GetValueOrDefault(s.Id))).ToList();

        var corpus = snap.Corpus;
        var firstBySource = new Dictionary<string, int>();
        var delays = new Dictionary<string, List<double>>();
        var topicCounts = new Dictionary<string, Dictionary<string, int>>();
        foreach (var ev in result.Events)
        {
            var origin = ev.Origin;
            firstBySource[origin.SourceId] = firstBySource.GetValueOrDefault(origin.SourceId) + 1;
            var topic = result.TopicOfEvent(ev.Id);
            foreach (var first in ev.Articles.GroupBy(a => a.SourceId).Select(g => g.MinBy(a => a.PublishedAt)!))
            {
                if (first.Id != origin.Id)
                {
                    if (!delays.TryGetValue(first.SourceId, out var list)) delays[first.SourceId] = list = [];
                    list.Add((first.PublishedAt - origin.PublishedAt).TotalMinutes);
                }
                if (topic is { IsNoise: false })
                {
                    if (!topicCounts.TryGetValue(first.SourceId, out var tc)) topicCounts[first.SourceId] = tc = [];
                    tc[topic.Id] = tc.GetValueOrDefault(topic.Id) + 1;
                }
            }
        }

        var reprints = corpus.Publications.SelectMany(p => p.Articles.Where(a => a.Id != p.Origin.Id)).Select(a => a.Id).ToHashSet();
        var start = result.Now.AddDays(-7);
        return sources.Select(s =>
        {
            var arts = corpus.Articles.Where(a => a.SourceId == s.Id).ToList();
            var events = result.Events.Count(e => e.Articles.Any(a => a.SourceId == s.Id));
            var h = health.GetValueOrDefault(s.Id);
            var daily = new double[7];
            foreach (var a in arts)
            {
                var d = (int)Math.Floor((a.PublishedAt - start).TotalDays);
                if (d is >= 0 and < 7) daily[d]++;
            }
            return new SourceStatsDto(
                s.Id, s.Name, s.SiteUrl, s.IsEnabled, arts.Count,
                events == 0 ? 0 : (double)firstBySource.GetValueOrDefault(s.Id) / events,
                arts.Count == 0 ? 0 : 1 - (double)arts.Count(a => reprints.Contains(a.Id)) / arts.Count,
                delays.TryGetValue(s.Id, out var dl) && dl.Count > 0 ? Median(dl) : null,
                h?.LastSuccessAt, h?.LastError,
                (topicCounts.GetValueOrDefault(s.Id) ?? [])
                    .OrderByDescending(kv => kv.Value).Take(3)
                    .Select(kv => (kv.Key, result.FindTopic(kv.Key)?.Title ?? kv.Key, kv.Value)).ToList(),
                daily);
        })
        .OrderByDescending(s => s.Articles)
        .ToList();
    }

    // ── Пошук за змістом ─────────────────────────────────────────────────────
    public async Task<SearchResultDto> SearchAsync(string query, string? pipelineId, CancellationToken ct)
    {
        query = query.Trim();
        if (query.Length < 2 || await LoadAsync(pipelineId, ct) is not var (snap, result)) return new SearchResultDto(query, 0, []);

        var embedder = registry.Embedder(result.Definition.EmbedderId);
        var q = Domain.VectorMath.Normalize((await embedder.EmbedAsync([query], ct))[0]);
        var corpus = snap.Corpus;

        var hits = corpus.Publications
            .Select(p => (p, score: (double)VectorMath.Dot(q, result.PublicationVectors[p.Id])))
            .Where(x => x.score >= 0.12)
            .OrderByDescending(x => x.score)
            .Take(40)
            .ToList();

        var groups = hits
            .GroupBy(x => FindTopicForPublication(result, x.p.Id)?.Id ?? "")
            .Select(g =>
            {
                var topic = g.Key.Length == 0 ? null : result.FindTopic(g.Key);
                return new SearchGroup(
                    topic is null || topic.IsNoise ? null : Summary(topic, result),
                    g.Select(x => new SearchHit(Dto(x.p.Origin, corpus), Math.Round(x.score, 3))).ToList());
            })
            .OrderByDescending(g => g.Hits.Max(h => h.Score))
            .ToList();

        return new SearchResultDto(query, hits.Count, groups);
    }

    public async Task<IReadOnlyList<ArticleDto>> GetArticlesAsync(IEnumerable<string> ids, CancellationToken ct)
    {
        var snap = await coordinator.EnsureBuiltAsync(ct);
        var set = ids.ToHashSet();
        return snap.Corpus.Articles.Where(a => set.Contains(a.Id)).Select(a => Dto(a, snap.Corpus)).ToList();
    }

    // ── Допоміжні ─────────────────────────────────────────────────────────────
    private static int CountSince(Topic t, DateTimeOffset from) => t.Articles.Count(a => a.PublishedAt >= from);

    private static Topic? FindTopicContaining(PipelineResult r, string eventId)
    {
        var top = r.TopicOfEvent(eventId);
        return top?.Children.FirstOrDefault(c => c.Events.Any(e => e.Id == eventId)) ?? top;
    }

    private static Topic? FindTopicForPublication(PipelineResult r, string pubId) =>
        r.EventOfPublication(pubId) is { } ev ? r.TopicOfEvent(ev.Id) : null;

    private static TopicSummary Summary(Topic t, PipelineResult r)
    {
        var parent = t.ParentId is null ? null : r.FindTopic(t.ParentId);
        return new TopicSummary(
            t.Id, t.Title, t.Keywords, t.ArticleCount, t.SourceCount, t.Trend, Math.Round(t.Sentiment, 2),
            t.LastSeenAt, Downsample(t.Hourly.Skip(Math.Max(0, t.Hourly.Length - 48)).ToArray(), 4),
            parent?.Id, parent?.Title, t.Children.Count, ImageOf(t));
    }

    private static EventSummary EventSummary(NewsEvent e, PipelineResult r, Corpus c)
    {
        var topic = FindTopicContaining(r, e.Id);
        return new EventSummary(e.Id, e.Origin.Title, e.Origin.PublishedAt, e.LastSeenAt,
            topic is { IsNoise: false } ? topic.Id : null, topic is { IsNoise: false } ? topic.Title : null,
            e.SourceCount, e.ArticleCount, c.Source(e.Origin.SourceId).Name, ImageOf(e));
    }

    /// <summary>
    /// З якого моменту реально є дані: 5-й перцентиль часу публікації (поодинокі старі записи стрічок
    /// не повинні створювати враження, що зібрано цілий тиждень).
    /// </summary>
    private static DateTimeOffset? DataSince(Corpus c)
    {
        if (c.Articles.Count == 0) return null;
        var sorted = c.Articles.Select(a => a.PublishedAt).Order().ToList();
        return sorted[(int)(sorted.Count * 0.05)];
    }

    /// <summary>Картинка теми — з найсвіжішої події, що має картинку.</summary>
    private static string? ImageOf(Topic t) =>
        t.Events.OrderByDescending(e => e.LastSeenAt).Select(ImageOf).FirstOrDefault(u => u is not null);

    private static string? ImageOf(NewsEvent e) =>
        e.Origin.ImageUrl ?? e.Articles.OrderBy(a => a.PublishedAt).Select(a => a.ImageUrl).FirstOrDefault(u => u is not null);

    private static ArticleDto Dto(Article a, Corpus c) =>
        new(a.Id, a.Title, a.Lead, a.Url, a.SourceId, c.Source(a.SourceId).Name, a.PublishedAt, c.Sentiment.GetValueOrDefault(a.Id), a.ImageUrl);

    private static List<EntityCount> TopEntities(IEnumerable<Article> articles, Corpus c, int take) =>
        articles.SelectMany(a => (c.Entities.GetValueOrDefault(a.Id) ?? []).DistinctBy(e => e.Normalized))
            .Where(e => e.Type != EntityType.Misc)
            .GroupBy(e => (e.Normalized, e.Type))
            .Select(g => new EntityCount(DisplayName(g.Key.Normalized, g), g.Key.Type, g.Count()))
            .Where(e => e.Count >= 2)
            .OrderByDescending(e => e.Count).ThenBy(e => e.Name, StringComparer.Ordinal)
            .Take(take)
            .ToList();

    /// <summary>Словникові сутності мають канонічну назву («Київ»); решта — найчастіша форма в тексті.</summary>
    private static string DisplayName(string normalized, IEnumerable<EntityMention> mentions) =>
        normalized.Length > 0 && char.IsUpper(normalized[0])
            ? normalized
            : mentions.GroupBy(e => e.Surface).MaxBy(s => s.Count())!.Key;

    private static double[] Downsample(double[] xs, int bucket)
    {
        var n = (xs.Length + bucket - 1) / bucket;
        var r = new double[n];
        for (var i = 0; i < xs.Length; i++) r[i / bucket] += xs[i];
        return r;
    }

    private static double Median(List<double> xs)
    {
        var s = xs.Order().ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    private static SourceStatsDto Empty(Source s, FeedHealth? h) =>
        new(s.Id, s.Name, s.SiteUrl, s.IsEnabled, 0, 0, 0, null, h?.LastSuccessAt, h?.LastError, [], new double[7]);
}
