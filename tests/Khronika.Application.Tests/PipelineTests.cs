using Khronika.Application.Pipelines;
using Khronika.Application.Ports;
using Khronika.Domain;

namespace Khronika.Application.Tests;

/// <summary>Фейкові адаптери: вектор = one-hot за «темою» в заголовку (до двокрапки).</summary>
internal sealed class FakeEmbedder : ITextEmbedder
{
    public static readonly string[] Topics = ["alpha", "beta", "gamma", "delta"];
    public string Id => "fake";
    public string DisplayName => "fake";
    public bool IsAvailable => true;

    public Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct) =>
        Task.FromResult(texts.Select(t =>
        {
            var v = new float[Topics.Length + 1];
            var idx = Array.FindIndex(Topics, k => t.StartsWith(k, StringComparison.Ordinal));
            v[idx < 0 ? Topics.Length : idx] = 1;
            return v;
        }).ToArray());
}

internal sealed class ThresholdMatcher(double threshold) : IEventMatcher
{
    public string Id => "fake-matcher";
    public string DisplayName => "fake";
    public bool IsAvailableFor(string embedderId) => true;
    public double Score(EventMatchFeatures f, string embedderId) => f.CosCentroid;
    public double ThresholdFor(string embedderId) => threshold;
}

/// <summary>Кластеризатор: точки з однаковим вектором — один кластер.</summary>
internal sealed class ExactClusterer : ITopicClusterer
{
    public string Id => "exact";
    public string DisplayName => "exact";

    public int[] Cluster(IReadOnlyList<float[]> points, IReadOnlyList<double> weights, ClusteringOptions options)
    {
        var keys = points.Select(p => string.Join(",", p)).ToList();
        var ids = keys.Distinct().Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i);
        return keys.Select(k => keys.Count(x => x == k) > 1 ? ids[k] : -1).ToArray();
    }
}

internal sealed class NoDuplicates : IDuplicateDetector
{
    public string? FindDuplicateOf(Article article) => null;
    public void Index(Article article) { }
    public void Reset() { }
}

internal sealed class NoEntities : IEntityExtractor
{
    public IReadOnlyList<EntityMention> Extract(string text) => [];
}

internal sealed class ZeroSentiment : ISentimentModel
{
    public string Id => "zero";
    public float Predict(string text) => 0;
}

internal sealed class FirstTitleLabeler : ITopicLabeler
{
    public TopicLabel Label(IReadOnlyList<Article> members, IReadOnlyList<Article> background, IReadOnlyList<EntityMention> entities) =>
        new(members[0].Title, []);
}

internal sealed class MemoryCache : IEmbeddingCache
{
    private readonly Dictionary<(string, string), float[]> _d = new();
    public bool TryGet(string embedderId, string articleId, out float[] vector) => _d.TryGetValue((embedderId, articleId), out vector!);
    public void Set(string embedderId, string articleId, float[] vector) => _d[(embedderId, articleId)] = vector;
}

public class PipelineRunnerTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 23, 18, 0, 0, TimeSpan.Zero);
    private static readonly PipelineDefinition Def = new("p", "Test", "fake", "fake-matcher", "exact");

    private static Article A(string id, string topic, double hoursAgo) => new()
    {
        Id = id, SourceId = "s" + id, Url = $"https://x.example/{id}", Title = $"{topic}: {id}",
        PublishedAt = Now.AddHours(-hoursAgo),
    };

    private static (PipelineRunner Runner, CorpusBuilder Builder) Create(double threshold = 0.9)
    {
        var registry = new ComponentRegistry([new FakeEmbedder()], [new ThresholdMatcher(threshold)], [new ExactClusterer()]);
        var runner = new PipelineRunner(registry, new FirstTitleLabeler(), new MemoryCache(), new PipelineSettings());
        return (runner, new CorpusBuilder(new NoDuplicates(), new NoEntities(), new ZeroSentiment()));
    }

    [Fact]
    public async Task Same_topic_articles_within_window_form_one_event()
    {
        var (runner, builder) = Create();
        var corpus = builder.Build([], [A("1", "alpha", 5), A("2", "alpha", 4), A("3", "beta", 3)], Now);
        var result = await runner.RunAsync(Def, corpus, null, CancellationToken.None);
        result.Events.Count.ShouldBe(2);
        result.Events.Single(e => e.ArticleCount == 2).Articles.Select(a => a.Id).ShouldBe(["1", "2"], ignoreOrder: true);
    }

    [Fact]
    public async Task Closed_event_does_not_accept_articles()   // інваріант 4
    {
        var (runner, builder) = Create();
        var corpus = builder.Build([], [A("old", "alpha", 100), A("new", "alpha", 2)], Now);
        var result = await runner.RunAsync(Def, corpus, null, CancellationToken.None);
        result.Events.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Each_article_belongs_to_exactly_one_event()   // інваріант 3
    {
        var (runner, builder) = Create(threshold: 0.0);
        var articles = Enumerable.Range(0, 20).Select(i => A($"a{i}", FakeEmbedder.Topics[i % 4], 40 - i)).ToList();
        var result = await runner.RunAsync(Def, builder.Build([], articles, Now), null, CancellationToken.None);
        result.Events.SelectMany(e => e.Articles).Select(a => a.Id).ShouldBe(articles.Select(a => a.Id), ignoreOrder: true);
    }

    [Fact]
    public async Task Rerun_on_same_corpus_is_deterministic_and_keeps_topic_ids()
    {
        var (runner, builder) = Create();
        var articles = new[] { A("1", "alpha", 70), A("2", "alpha", 69), A("3", "alpha", 10), A("4", "alpha", 9), A("5", "beta", 3) };
        var corpus = builder.Build([], articles, Now);
        var first = await runner.RunAsync(Def, corpus, null, CancellationToken.None);
        var second = await runner.RunAsync(Def, corpus, first, CancellationToken.None);
        second.Events.Select(e => e.Id).ShouldBe(first.Events.Select(e => e.Id));
        second.Topics.Select(t => t.Id).ShouldBe(first.Topics.Select(t => t.Id), ignoreOrder: true);
    }

    [Fact]
    public async Task Articles_after_now_are_ignored()
    {
        var (runner, builder) = Create();
        var corpus = builder.Build([], [A("past", "alpha", 1), A("future", "alpha", -2)], Now);
        corpus.Articles.Select(a => a.Id).ShouldBe(["past"]);
        (await runner.RunAsync(Def, corpus, null, CancellationToken.None)).Events.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Training_samples_have_positives_and_negatives()
    {
        var (runner, builder) = Create();
        var articles = new[] { A("1", "alpha", 5), A("2", "alpha", 4), A("3", "beta", 3), A("4", "beta", 2) };
        var corpus = builder.Build([], articles, Now);
        var vectors = await runner.EmbedPublicationsAsync(new FakeEmbedder(), corpus, CancellationToken.None);
        var gold = new Dictionary<string, string> { ["1"] = "e1", ["2"] = "e1", ["3"] = "e2", ["4"] = "e2" };
        var samples = runner.BuildTrainingSamples(corpus, vectors, gold);
        samples.ShouldContain(s => s.SameEvent);
        samples.ShouldContain(s => !s.SameEvent);
    }
}

public class TopicIdentityTests
{
    private static readonly DateTimeOffset At = new(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Подія зі статтями; "a3" — три статті a3/0, a3/1, a3/2.</summary>
    private static NewsEvent E(string id, params string[] articles)
    {
        var e = new NewsEvent { Id = id };
        foreach (var a in articles)
            e.Publications.Add(Publication.StartWith(new Article { Id = a, SourceId = "s", Url = "u", Title = a, PublishedAt = At }));
        return e;
    }

    /// <summary>Тема, де кожна подія — одна стаття з тим самим ім'ям.</summary>
    private static Topic T(string id, params string[] events)
    {
        var t = new Topic { Id = id, Title = id };
        foreach (var e in events) t.Events.Add(E(e, e));
        return t;
    }

    private static string[] Range(string prefix, int from, int count) =>
        Enumerable.Range(from, count).Select(i => $"{prefix}{i}").ToArray();

    [Fact]
    public void Topic_with_mostly_same_events_keeps_previous_id()   // інваріант 6
    {
        var previous = new[] { T("old-1", "a", "b", "c"), T("old-2", "x", "y") };
        var current = new[] { T("new-1", "a", "b", "c", "d"), T("new-2", "z") };
        TopicIdentity.Stabilize(current, previous);
        current[0].Id.ShouldBe("old-1");
        current[1].Id.ShouldBe("new-2");
    }

    [Fact]
    public void Low_overlap_gets_new_id()
    {
        var previous = new[] { T("old", "a", "b", "c", "d") };
        var current = new[] { T("new", "a", "x", "y", "z") };
        TopicIdentity.Stabilize(current, previous);
        current[0].Id.ShouldBe("new");
    }

    [Fact]
    public void Ids_stay_unique_after_matching()
    {
        var previous = new[] { T("t-a", "a", "b") };
        var current = new[] { T("t-x", "a", "b"), T("t-a", "q") };
        TopicIdentity.Stabilize(current, previous);
        current.Select(t => t.Id).Distinct().Count().ShouldBe(2);
        current[0].Id.ShouldBe("t-a");
    }

    [Fact]
    public void Fast_growing_topic_keeps_id()   // 10 → 25 подій: Jaccard 0.4, але це та сама тема
    {
        var previous = new[] { T("old", Range("e", 0, 10)) };
        var current = new[] { T("new", Range("e", 0, 25)) };
        TopicIdentity.Stabilize(current, previous);
        current[0].Id.ShouldBe("old");
    }

    [Fact]
    public void Merged_topics_take_id_of_the_larger_one()
    {
        var previous = new[] { T("small", "a", "b"), T("big", Range("e", 0, 20)) };
        var current = new[] { T("merged", [.. Range("e", 0, 20), "a", "b"]) };
        TopicIdentity.Stabilize(current, previous);
        current[0].Id.ShouldBe("big");
    }

    [Fact]
    public void Event_keeps_id_when_its_first_article_leaves_the_window()
    {
        var previous = new[] { E("e-a1", "a1", "a2", "a3"), E("e-b1", "b1") };
        var current = new[] { E("e-a2", "a2", "a3", "a4"), E("e-b1", "b1") };   // a1 видалена ковзним вікном
        TopicIdentity.StabilizeEvents(current, previous);
        current[0].Id.ShouldBe("e-a1");
        current[1].Id.ShouldBe("e-b1");
    }

    [Fact]
    public void Topic_keeps_id_when_its_events_are_renamed()
    {
        var previous = new[] { T("t-e-a1", "a1", "a2", "a3", "a4") };
        var renamed = new Topic { Id = "t-e-a2", Title = "x" };
        renamed.Events.Add(E("e-a2", "a2", "a3", "a4", "a5"));   // події перерахувались, статті ті самі
        TopicIdentity.Stabilize([renamed], previous);
        renamed.Id.ShouldBe("t-e-a1");
    }
}
