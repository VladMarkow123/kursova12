using System.Diagnostics;
using Khronika.Application.Ports;
using Khronika.Domain;

namespace Khronika.Application.Pipelines;

/// <summary>Реєстр змінних компонентів конвеєра (усі адаптери портів A/B/C).</summary>
public sealed class ComponentRegistry(
    IEnumerable<ITextEmbedder> embedders,
    IEnumerable<IEventMatcher> matchers,
    IEnumerable<ITopicClusterer> clusterers)
{
    public IReadOnlyList<ITextEmbedder> Embedders { get; } = embedders.ToList();
    public IReadOnlyList<IEventMatcher> Matchers { get; } = matchers.ToList();
    public IReadOnlyList<ITopicClusterer> Clusterers { get; } = clusterers.ToList();

    public ITextEmbedder Embedder(string id) => Embedders.FirstOrDefault(e => e.Id == id) ?? throw Missing("embedder", id);
    public IEventMatcher Matcher(string id) => Matchers.FirstOrDefault(m => m.Id == id) ?? throw Missing("matcher", id);
    public ITopicClusterer Clusterer(string id) => Clusterers.FirstOrDefault(c => c.Id == id) ?? throw Missing("clusterer", id);

    public bool IsAvailable(PipelineDefinition d) =>
        Embedders.Any(e => e.Id == d.EmbedderId && e.IsAvailable) &&
        Matchers.Any(m => m.Id == d.MatcherId && m.IsAvailableFor(d.EmbedderId)) &&
        Clusterers.Any(c => c.Id == d.ClustererId);

    private static KeyNotFoundException Missing(string kind, string id) => new($"Unknown {kind} '{id}'.");
}

public sealed record PipelineSettings
{
    public double EventActiveHours { get; init; } = 48;
    public int CandidateCount { get; init; } = 10;
    /// <summary>Ковзне вікно аналізу і зберігання: усе старше видаляється (крім розмічених вручну статей).</summary>
    public double TopicWindowDays { get; init; } = 7;
    public int SubtopicMinEvents { get; init; } = 6;
    public int MaxSubtopics { get; init; } = 6;
    public int Seed { get; init; } = 42;
}

/// <summary>
/// Виконує конвеєр A×B×C над корпусом: вектори → онлайн-події → теми/підтеми → назви → тренди.
/// Детермінований: той самий корпус і налаштування дають ті самі Id подій і тем.
/// </summary>
public sealed class PipelineRunner(
    ComponentRegistry registry,
    ITopicLabeler labeler,
    IEmbeddingCache cache,
    PipelineSettings settings)
{
    public async Task<PipelineResult> RunAsync(PipelineDefinition definition, Corpus corpus, PipelineResult? previous, CancellationToken ct)
    {
        var total = Stopwatch.StartNew();
        var embedder = registry.Embedder(definition.EmbedderId);
        var matcher = registry.Matcher(definition.MatcherId);
        var clusterer = registry.Clusterer(definition.ClustererId);

        var sw = Stopwatch.StartNew();
        var vectors = await EmbedPublicationsAsync(embedder, corpus, ct);
        var embedMs = sw.ElapsedMilliseconds;

        sw.Restart();
        var events = AssignEvents(corpus, vectors, matcher, embedder.Id, ct);
        TopicIdentity.StabilizeEvents(events, previous?.Events ?? []);
        var assignMs = sw.ElapsedMilliseconds;

        sw.Restart();
        var topics = BuildTopics(corpus, events, clusterer, embedder.Id);
        var clusterMs = sw.ElapsedMilliseconds;

        sw.Restart();
        TopicIdentity.Stabilize(topics, previous?.Topics ?? []);
        Enrich(corpus, topics);
        var enrichMs = sw.ElapsedMilliseconds;

        return new PipelineResult
        {
            Definition = definition,
            Now = corpus.Now,
            Events = events,
            Topics = topics.OrderByDescending(t => t.ArticleCount).ThenBy(t => t.Id, StringComparer.Ordinal).ToList(),
            Timings = new PipelineTimings(embedMs, assignMs, clusterMs, enrichMs, total.ElapsedMilliseconds),
            PublicationVectors = vectors,
        };
    }

    // ── A: вектори публікацій (за текстом оригіналу) ──────────────────────────
    public async Task<Dictionary<string, float[]>> EmbedPublicationsAsync(ITextEmbedder embedder, Corpus corpus, CancellationToken ct)
    {
        var result = new Dictionary<string, float[]>();
        var cacheable = !embedder.Id.StartsWith("tfidf", StringComparison.Ordinal); // TF-IDF залежить від корпусу
        if (!cacheable) await embedder.PrepareAsync(corpus.Publications.Select(p => p.Origin.AnalysisText).ToList(), ct);

        var missing = new List<Publication>();
        foreach (var p in corpus.Publications)
        {
            if (cacheable && cache.TryGet(embedder.Id, p.Origin.Id, out var v)) result[p.Id] = v;
            else missing.Add(p);
        }

        const int batch = 32;
        for (var i = 0; i < missing.Count; i += batch)
        {
            var chunk = missing.Skip(i).Take(batch).ToList();
            var vecs = await embedder.EmbedAsync(chunk.Select(p => p.Origin.AnalysisText).ToList(), ct);
            for (var j = 0; j < chunk.Count; j++)
            {
                var v = VectorMath.Normalize(vecs[j]);
                result[chunk[j].Id] = v;
                if (cacheable) cache.Set(embedder.Id, chunk[j].Origin.Id, v);
            }
        }
        return result;
    }

    // ── B: онлайн-призначення подій ───────────────────────────────────────────
    public List<NewsEvent> AssignEvents(Corpus corpus, IReadOnlyDictionary<string, float[]> vectors, IEventMatcher matcher, string embedderId, CancellationToken ct)
    {
        var events = new List<NewsEvent>();
        var active = new List<NewsEvent>();
        var threshold = matcher.ThresholdFor(embedderId);
        var window = TimeSpan.FromHours(settings.EventActiveHours);

        foreach (var pub in corpus.Publications)
        {
            ct.ThrowIfCancellationRequested();
            var v = PubVector.Of(vectors[pub.Id]);
            var t = pub.Origin.PublishedAt;
            Prune(active, t, window);

            NewsEvent? best = null;
            var bestScore = double.MinValue;
            foreach (var candidate in Candidates(active, v))
            {
                var score = matcher.Score(FeatureBuilder.Build(corpus, pub, v, candidate), embedderId);
                if (score >= threshold && score > bestScore) { best = candidate; bestScore = score; }
            }

            if (best is null)
            {
                best = new NewsEvent { Id = "e-" + pub.Id, FirstSeenAt = t, LastSeenAt = t };
                events.Add(best);
                active.Add(best);
            }
            best.Absorb(pub, v.Dense, corpus);
        }
        return events;
    }

    /// <summary>Інваріант 4: закрита подія (без статей довше за вікно) не приймає нових — прибираємо з активних.</summary>
    private static void Prune(List<NewsEvent> active, DateTimeOffset t, TimeSpan window) =>
        active.RemoveAll(e => t - e.LastSeenAt > window);

    /// <summary>Top-k активних подій за схожістю з центроїдом (часткове сортування вставкою).</summary>
    private List<NewsEvent> Candidates(List<NewsEvent> active, PubVector v)
    {
        var k = settings.CandidateCount;
        var top = new List<(NewsEvent E, float Cos)>(k + 1);
        foreach (var e in active)
        {
            var cos = v.Dot(e.Centroid);
            if (top.Count == k && cos <= top[^1].Cos) continue;
            var pos = top.FindIndex(x => x.Cos < cos);
            top.Insert(pos < 0 ? top.Count : pos, (e, cos));
            if (top.Count > k) top.RemoveAt(k);
        }
        return top.Select(x => x.E).ToList();
    }

    /// <summary>Вибірка для навчання B3: кандидати як в онлайн-алгоритмі, але стан подій — з істини.</summary>
    public List<(EventMatchFeatures Features, bool SameEvent)> BuildTrainingSamples(
        Corpus corpus, IReadOnlyDictionary<string, float[]> vectors, IReadOnlyDictionary<string, string> goldEventOfArticle)
    {
        var samples = new List<(EventMatchFeatures, bool)>();
        var gold = new Dictionary<string, NewsEvent>();
        var active = new List<NewsEvent>();
        var window = TimeSpan.FromHours(settings.EventActiveHours);

        foreach (var pub in corpus.Publications)
        {
            if (!goldEventOfArticle.TryGetValue(pub.Origin.Id, out var goldId)) continue;
            var v = PubVector.Of(vectors[pub.Id]);
            var t = pub.Origin.PublishedAt;
            Prune(active, t, window);
            var candidates = Candidates(active, v);
            if (gold.TryGetValue(goldId, out var truth) && active.Contains(truth) && !candidates.Contains(truth))
                candidates.Add(truth);

            foreach (var c in candidates)
                samples.Add((FeatureBuilder.Build(corpus, pub, v, c), c.Id == goldId));

            if (!gold.TryGetValue(goldId, out var ev))
            {
                ev = new NewsEvent { Id = goldId, FirstSeenAt = t, LastSeenAt = t };
                gold[goldId] = ev;
            }
            if (!active.Contains(ev)) active.Add(ev);
            ev.Absorb(pub, v.Dense, corpus);
        }
        return samples;
    }

    // ── C: теми і підтеми ────────────────────────────────────────────────────
    private List<Topic> BuildTopics(Corpus corpus, List<NewsEvent> events, ITopicClusterer clusterer, string embedderId)
    {
        var from = corpus.Now - TimeSpan.FromDays(settings.TopicWindowDays);
        var window = events.Where(e => e.LastSeenAt >= from).ToList();
        if (window.Count == 0) return [];

        var topics = Group(window, clusterer, new ClusteringOptions(0, settings.Seed, embedderId));
        foreach (var topic in topics.Where(t => !t.IsNoise && t.Events.Count >= settings.SubtopicMinEvents))
        {
            // Широка тема може розпастися на багато дрібних груп — лишаємо найбільші (решта подій — у самій темі).
            var subs = Group(topic.Events, clusterer, new ClusteringOptions(1, settings.Seed, embedderId))
                .Where(s => !s.IsNoise)
                .OrderByDescending(s => s.ArticleCount).ThenBy(s => s.Id, StringComparer.Ordinal)
                .Take(settings.MaxSubtopics)
                .ToList();
            if (subs.Count < 2) continue;
            foreach (var s in subs.Where(s => s.Events.Count < topic.Events.Count))
            {
                s.Id = "s-" + s.Id[2..];
                s.ParentId = topic.Id;
                topic.Children.Add(s);
            }
            if (topic.Children.Count < 2) topic.Children.Clear();
        }
        return topics;
    }

    private static List<Topic> Group(List<NewsEvent> events, ITopicClusterer clusterer, ClusteringOptions options)
    {
        var labels = events.Count == 1
            ? [-1]
            : clusterer.Cluster(events.Select(e => e.Centroid).ToList(), events.Select(e => (double)e.ArticleCount).ToList(), options);

        var topics = new List<Topic>();
        foreach (var group in events.Select((e, i) => (e, label: labels[i])).GroupBy(x => x.label))
        {
            if (group.Key < 0)
            {
                // шум: кожна подія — окрема «тема» (позначена як шум, у treemap не потрапляє, якщо мала)
                topics.AddRange(group.Select(x => NewTopic([x.e], isNoise: true)));
            }
            else topics.Add(NewTopic(group.Select(x => x.e).ToList(), isNoise: false));
        }
        return topics;
    }

    private static Topic NewTopic(List<NewsEvent> members, bool isNoise)
    {
        var first = members.MinBy(e => e.FirstSeenAt)!;
        var topic = new Topic { Id = "t-" + first.Id, Title = first.Origin.Title, IsNoise = isNoise };
        topic.Events.AddRange(members.OrderByDescending(e => e.LastSeenAt));
        topic.Centroid = VectorMath.Centroid(members.Select(e => e.Centroid).ToList());
        return topic;
    }

    // ── Назви, тренди, тональність ────────────────────────────────────────────
    private void Enrich(Corpus corpus, List<Topic> topics)
    {
        var background = corpus.Publications.Select(p => p.Origin).ToList();
        foreach (var topic in topics.Concat(topics.SelectMany(t => t.Children)))
        {
            var members = topic.Events.SelectMany(e => e.Publications).Select(p => p.Origin).ToList();
            var entities = members.SelectMany(a => corpus.Entities.GetValueOrDefault(a.Id) ?? []).ToList();
            var label = labeler.Label(members, background, entities);
            topic.Title = label.Title;
            topic.Keywords = label.Keywords;

            var hours = (int)(settings.TopicWindowDays * 24);
            var start = corpus.Now - TimeSpan.FromHours(hours);
            var hourly = new double[hours];
            foreach (var a in topic.Articles)
            {
                var idx = (int)Math.Floor((a.PublishedAt - start).TotalHours);
                if (idx >= 0 && idx < hours) hourly[idx] += 1;
            }
            topic.Hourly = hourly;
            var age = (int)Math.Floor((corpus.Now - topic.Articles.Min(a => a.PublishedAt)).TotalHours);
            topic.Trend = TrendDetector.Detect(hourly, age);
            var scores = topic.Articles.Select(a => corpus.Sentiment.GetValueOrDefault(a.Id)).ToList();
            topic.Sentiment = scores.Count == 0 ? 0 : scores.Average();
        }
    }
}
