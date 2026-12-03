using Khronika.Domain;

namespace Khronika.Application.Pipelines;

/// <summary>Комбінація підходів A×B×C (docs/02 §2.7).</summary>
public sealed record PipelineDefinition(string Id, string Name, string EmbedderId, string MatcherId, string ClustererId, string Description = "");

/// <summary>Спільні для всіх конвеєрів дані: статті, публікації, збагачення.</summary>
public sealed class Corpus
{
    public required IReadOnlyList<Source> Sources { get; init; }
    public required IReadOnlyList<Article> Articles { get; init; }
    public required IReadOnlyList<Publication> Publications { get; init; }
    public required IReadOnlyDictionary<string, IReadOnlyList<EntityMention>> Entities { get; init; }
    public required IReadOnlyDictionary<string, float> Sentiment { get; init; }
    public required DateTimeOffset Now { get; init; }

    private readonly Dictionary<string, ArticleFeatures> _features = new();

    /// <summary>Ознаки статті (терміни заголовка, числа, сутності) — рахуються один раз на корпус.</summary>
    public ArticleFeatures FeaturesOf(Article a)
    {
        if (!_features.TryGetValue(a.Id, out var f))
            _features[a.Id] = f = ArticleFeatures.Of(a, Entities.GetValueOrDefault(a.Id) ?? []);
        return f;
    }

    private Dictionary<string, Article>? _byId;
    private Dictionary<string, Source>? _sources;
    private Dictionary<string, Publication>? _pubs;

    public Article Article(string id) => (_byId ??= Articles.ToDictionary(a => a.Id))[id];
    public Source Source(string id) => (_sources ??= Sources.ToDictionary(s => s.Id)).GetValueOrDefault(id) ?? new Source(id, id, "", "");
    public Publication Publication(string id) => (_pubs ??= Publications.ToDictionary(p => p.Id))[id];
}

/// <summary>
/// Подія (у межах конвеєра). Id = Id першої публікації — детермінований при повторі;
/// між перерахунками успадковується від попередньої події з тими самими статтями (TopicIdentity).
/// </summary>
public sealed class NewsEvent
{
    public required string Id { get; set; }
    public List<Publication> Publications { get; } = [];
    public List<float[]> Vectors { get; } = [];
    public float[] Centroid { get; set; } = [];
    public DateTimeOffset FirstSeenAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }

    public IEnumerable<Article> Articles => Publications.SelectMany(p => p.Articles);
    public int ArticleCount => Publications.Sum(p => p.Weight);
    public int SourceCount => Articles.Select(a => a.SourceId).Distinct().Count();
    public Article Origin => Publications.Select(p => p.Origin).MinBy(a => a.PublishedAt)!;

    // ── Інкрементальні агрегати для ознак B (оновлюються в Absorb, без перерахунку всієї події) ──
    private float[]? _sum;
    internal float[] OriginVector { get; private set; } = [];
    internal IReadOnlySet<string> OriginTitleTerms { get; private set; } = new HashSet<string>();
    internal HashSet<string> Persons { get; } = [];
    internal HashSet<string> Organizations { get; } = [];
    internal HashSet<string> Locations { get; } = [];
    internal HashSet<string> Numbers { get; } = [];
    internal HashSet<string> SourceIds { get; } = [];
    internal DateTimeOffset FirstArticleAt { get; private set; } = DateTimeOffset.MaxValue;
    internal DateTimeOffset LastArticleAt { get; private set; } = DateTimeOffset.MinValue;
    internal int ArticleCountCached { get; private set; }

    /// <summary>Додати публікацію: центроїд — нормалізована сума (O(вимірності)), агрегати — об'єднання множин.</summary>
    public void Absorb(Publication pub, float[] vector, Corpus corpus)
    {
        var isOrigin = Publications.Count == 0 || pub.Origin.PublishedAt < Origin.PublishedAt;
        Publications.Add(pub);
        Vectors.Add(vector);
        _sum ??= new float[vector.Length];
        for (var i = 0; i < vector.Length; i++) _sum[i] += vector[i];
        Centroid = VectorMath.Normalize(_sum);

        var f = corpus.FeaturesOf(pub.Origin);
        if (isOrigin)
        {
            OriginVector = vector;
            OriginTitleTerms = f.TitleTerms;
        }
        Persons.UnionWith(f.Persons);
        Organizations.UnionWith(f.Organizations);
        Locations.UnionWith(f.Locations);
        Numbers.UnionWith(f.Numbers);
        foreach (var a in pub.Articles)
        {
            SourceIds.Add(a.SourceId);
            if (a.PublishedAt < FirstArticleAt) FirstArticleAt = a.PublishedAt;
            if (a.PublishedAt > LastArticleAt) LastArticleAt = a.PublishedAt;
        }
        ArticleCountCached += pub.Weight;
        if (LastArticleAt > LastSeenAt) LastSeenAt = LastArticleAt;
        if (pub.Origin.PublishedAt < FirstSeenAt) FirstSeenAt = pub.Origin.PublishedAt;
    }
}

public sealed class Topic
{
    public required string Id { get; set; }
    public string? ParentId { get; set; }
    public required string Title { get; set; }
    public IReadOnlyList<string> Keywords { get; set; } = [];
    public List<NewsEvent> Events { get; } = [];
    public List<Topic> Children { get; } = [];
    public float[] Centroid { get; set; } = [];
    public TrendState Trend { get; set; } = new(TrendStatus.Stable, 1, 0, 0, 0);
    public double[] Hourly { get; set; } = [];
    public double Sentiment { get; set; }
    public bool IsNoise { get; set; }

    public IEnumerable<Article> Articles => Events.SelectMany(e => e.Articles);
    public int ArticleCount => Events.Sum(e => e.ArticleCount);
    public int SourceCount => Articles.Select(a => a.SourceId).Distinct().Count();
    public DateTimeOffset FirstSeenAt => Events.Min(e => e.FirstSeenAt);
    public DateTimeOffset LastSeenAt => Events.Max(e => e.LastSeenAt);
}

public sealed record PipelineTimings(long EmbedMs, long AssignMs, long ClusterMs, long EnrichMs, long TotalMs);

public sealed class PipelineResult
{
    public required PipelineDefinition Definition { get; init; }
    public required DateTimeOffset Now { get; init; }
    public required IReadOnlyList<NewsEvent> Events { get; init; }
    public required IReadOnlyList<Topic> Topics { get; init; }
    public required PipelineTimings Timings { get; init; }
    public required IReadOnlyDictionary<string, float[]> PublicationVectors { get; init; }

    private Dictionary<string, NewsEvent>? _eventByPub;
    private Dictionary<string, Topic>? _topicByEvent;
    private Dictionary<string, Topic>? _topicById;

    public NewsEvent? EventOfPublication(string publicationId) =>
        (_eventByPub ??= Events.SelectMany(e => e.Publications.Select(p => (p.Id, e))).ToDictionary(x => x.Id, x => x.e))
        .GetValueOrDefault(publicationId);

    /// <summary>Тема верхнього рівня для події.</summary>
    public Topic? TopicOfEvent(string eventId) =>
        (_topicByEvent ??= Topics.SelectMany(t => t.Events.Select(e => (e.Id, t))).ToDictionary(x => x.Id, x => x.t))
        .GetValueOrDefault(eventId);

    public Topic? FindTopic(string id) =>
        (_topicById ??= Topics.Concat(Topics.SelectMany(t => t.Children)).ToDictionary(t => t.Id))
        .GetValueOrDefault(id);
}
