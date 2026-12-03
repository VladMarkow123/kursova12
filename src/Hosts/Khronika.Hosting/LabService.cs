using System.Text.Json;
using Khronika.Adapters.Clustering;
using Khronika.Adapters.Feeds.Fixtures;
using Khronika.Adapters.Ml.Classic;
using Khronika.Application;
using Khronika.Application.Evaluation;
using Khronika.Application.Pipelines;
using Khronika.Application.Ports;
using Khronika.Domain.Evaluation;
using Microsoft.Extensions.Logging;

namespace Khronika.Hosting;

public sealed record TuningReport(string Matcher, string Embedder, string Parameter, double Best, double BestF1);

public sealed record TrainingSummary(string Embedder, MatcherTrainingReport Report);

/// <summary>Поточне значення параметра методу для представлення. Key: threshold, alpha або gamma.</summary>
public sealed record MethodParameter(string MethodId, string EmbedderId, string Key, double Value);

/// <summary>
/// «Лабораторія»: прогін усіх доступних конвеєрів на наборі з істиною, навчання B3, підбір порогів B1/B2.
/// Набори: seed 1 — train (B3), seed 3 — dev (пороги), seed 2 — test (звітні метрики, як на сайті).
/// </summary>
public sealed class LabService(
    AnalysisCoordinator coordinator,
    ComponentRegistry registry,
    CorpusBuilder corpusBuilder,
    PipelineRunner runner,
    ExperimentRunner experiments,
    IExperimentStore store,
    IAnnotationStore annotations,
    IMatcherTrainer trainer,
    LightGbmPairMatcher pairMatcher,
    MatcherModelPaths modelPaths,
    IThresholdStore thresholds,
    PipelineOptions pipelines,
    DataPaths paths,
    ILogger<LabService> logger)
{
    public const int TrainSeed = 1;
    public const int TestSeed = 2;
    public const int DevSeed = 3;

    public bool IsRunning { get; private set; }

    public async Task<IReadOnlyList<ExperimentResult>> RunExperimentsAsync(CancellationToken ct)
    {
        IsRunning = true;
        try
        {
            return await coordinator.ExclusiveAsync(async () =>
            {
                var data = FixtureGenerator.Generate(TestSeed);
                var corpus = corpusBuilder.Build(data.Sources, data.Articles, data.Now);
                var annotated = await annotations.GetAllAsync(ct);
                var results = new List<ExperimentResult>();
                foreach (var def in pipelines.Definitions.Where(registry.IsAvailable))
                {
                    var (result, _) = await experiments.RunAsync(def, corpus, data.Gold, $"fixtures-seed{TestSeed}", ct);
                    var withPairs = result with { AnnotatedPairs = await AnnotatedScoreAsync(def, annotated, ct) };
                    await store.SaveAsync(withPairs, ct);
                    results.Add(withPairs);
                    logger.LogInformation("Experiment {Pipeline}: events B3-F1 {F1:F3}, topics NMI {Nmi:F3}",
                        def.Id, result.EventBCubedF1.Value, result.TopicNmi.Value);
                }
                await WriteArtifactAsync(results, ct);
                return (IReadOnlyList<ExperimentResult>)results;
            }, ct);
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>Якість на вручну розмічених парах: чи поклав конвеєр обидві статті в одну подію.</summary>
    private async Task<PairScore?> AnnotatedScoreAsync(PipelineDefinition def, IReadOnlyList<AnnotationPair> pairs, CancellationToken ct)
    {
        var labelled = pairs.Where(p => p.Label != PairLabel.Unsure).ToList();
        var snap = coordinator.Current;
        if (labelled.Count < 10 || snap is null || !snap.Results.TryGetValue(def.Id, out var result)) return null;
        var eventOf = result.Events.SelectMany(e => e.Articles.Select(a => (a.Id, e.Id))).ToDictionary(x => x.Item1, x => x.Item2);
        var decisions = labelled
            .Where(p => eventOf.ContainsKey(p.ArticleAId) && eventOf.ContainsKey(p.ArticleBId))
            .Select(p => (eventOf[p.ArticleAId] == eventOf[p.ArticleBId], p.Label == PairLabel.Same));
        await Task.CompletedTask;
        return ClusteringMetrics.Pairs(decisions);
    }

    /// <summary>B3: навчання LightGBM для кожного доступного представлення на train-наборі.</summary>
    public async Task<IReadOnlyList<TrainingSummary>> TrainMatchersAsync(CancellationToken ct)
    {
        IsRunning = true;
        try
        {
            return await coordinator.ExclusiveAsync(async () =>
            {
                var data = FixtureGenerator.Generate(TrainSeed, timeShiftHours: 0);
                var corpus = corpusBuilder.Build(data.Sources, data.Articles, data.Now);
                var gold = data.Gold.ToDictionary(g => g.ArticleId, g => g.EventKey);
                var summaries = new List<TrainingSummary>();
                foreach (var embedder in registry.Embedders.Where(e => e.IsAvailable))
                {
                    var vectors = await runner.EmbedPublicationsAsync(embedder, corpus, ct);
                    var samples = runner.BuildTrainingSamples(corpus, vectors, gold);
                    var report = trainer.Train(samples, modelPaths.For(embedder.Id), seed: 42);
                    thresholds.Set($"{pairMatcher.Id}/{embedder.Id}", report.BestThreshold);
                    pairMatcher.Reload(embedder.Id);
                    summaries.Add(new TrainingSummary(embedder.Id, report));
                    logger.LogInformation("B3 for {Embedder}: {Samples} samples, val AUC {Auc:F3}", embedder.Id, report.Samples, report.ValidationAuc);
                }
                await File.WriteAllTextAsync(Path.Combine(paths.Models, "matcher-training.json"),
                    JsonSerializer.Serialize(summaries, new JsonSerializerOptions { WriteIndented = true }), ct);
                return (IReadOnlyList<TrainingSummary>)summaries;
            }, ct);
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>B1/B2: підбір порогу на dev-наборі (максимум B-cubed F1 подій).</summary>
    public async Task<IReadOnlyList<TuningReport>> TuneThresholdsAsync(CancellationToken ct)
    {
        IsRunning = true;
        try
        {
            return await coordinator.ExclusiveAsync(async () =>
            {
                var data = FixtureGenerator.Generate(DevSeed);
                var corpus = corpusBuilder.Build(data.Sources, data.Articles, data.Now);
                var gold = data.Gold.ToDictionary(g => g.ArticleId, g => g.EventKey);
                var reports = new List<TuningReport>();

                foreach (var embedder in registry.Embedders.Where(e => e.IsAvailable))
                {
                    var vectors = await runner.EmbedPublicationsAsync(embedder, corpus, ct);
                    var tfidf = embedder.Id.StartsWith("tfidf", StringComparison.Ordinal);
                    var grid = tfidf
                        ? Enumerable.Range(0, 26).Select(i => 0.10 + i * 0.02)
                        : Enumerable.Range(0, 56).Select(i => 0.40 + i * 0.01);   // донавчена e5 має ширшу шкалу схожості

                    foreach (var matcher in registry.Matchers.Where(m => m.Id is "cosine-threshold" or "cosine-time-decay"))
                    {
                        var key = $"{matcher.Id}/{embedder.Id}";
                        var scored = grid.Select(t =>
                        {
                            var events = runner.AssignEvents(corpus, vectors, new FixedThreshold(matcher, t), embedder.Id, ct);
                            return (t, f1: ClusteringMetrics.BCubed(PredictedEvents(events), gold).F1);
                        }).ToList();
                        var best = scored.MaxBy(x => x.f1);
                        thresholds.Set(key, Math.Round(best.t, 3));
                        reports.Add(new TuningReport(matcher.Id, embedder.Id, "threshold", best.t, best.f1));
                    }

                    reports.Add(await TuneLeidenGammaAsync(embedder.Id, corpus, data.Gold, ct));
                }
                return (IReadOnlyList<TuningReport>)reports;
            }, ct);
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>
    /// Роздільність γ для C3: шкала схожості e5 вузька (будь-які дві новини ~0.75–0.8), тож γ = 1 зливає теми.
    /// Повний конвеєр A+B2+C3 на dev-наборі, найкраще γ — за NMI тем.
    /// </summary>
    private async Task<TuningReport> TuneLeidenGammaAsync(string embedderId, Corpus corpus,
        IReadOnlyList<GoldLabel> gold, CancellationToken ct)
    {
        var key = KnnLeidenClusterer.GammaKey(embedderId);
        var def = new PipelineDefinition($"tune-leiden-{embedderId}", "tune", embedderId, "cosine-time-decay", "knn-leiden");
        var scored = new List<(double Gamma, double Nmi)>();
        foreach (var gamma in Enumerable.Range(0, 10).Select(i => 0.6 + i * 0.2))
        {
            thresholds.Set(key, Math.Round(gamma, 2));
            var (result, _) = await experiments.RunAsync(def, corpus, gold, $"fixtures-seed{DevSeed}", ct);
            scored.Add((gamma, result.TopicNmi.Value));
        }
        // За рівності NMI — менше γ (крупніші теми).
        var best = scored.OrderByDescending(x => Math.Round(x.Nmi, 4)).ThenBy(x => x.Gamma).First();
        thresholds.Set(key, Math.Round(best.Gamma, 2));
        return new TuningReport("knn-leiden", embedderId, "gamma", best.Gamma, best.Nmi);
    }

    public Task<IReadOnlyList<ExperimentResult>> HistoryAsync(CancellationToken ct) => store.GetAllAsync(ct);

    /// <summary>Параметри, які діють зараз для кожного доступного представлення (пороги, α, γ).</summary>
    public IReadOnlyList<MethodParameter> CurrentParameters()
    {
        var rows = new List<MethodParameter>();
        foreach (var embedder in registry.Embedders.Where(e => e.IsAvailable))
        {
            foreach (var matcher in registry.Matchers.Where(m => m.IsAvailableFor(embedder.Id)))
            {
                rows.Add(new MethodParameter(matcher.Id, embedder.Id, "threshold", matcher.ThresholdFor(embedder.Id)));
                if (matcher.Id == "cosine-time-decay")
                    rows.Add(new MethodParameter(matcher.Id, embedder.Id, "alpha", CosineTimeDecayMatcher.AlphaFor(thresholds, embedder.Id)));
            }
            rows.Add(new MethodParameter("knn-leiden", embedder.Id, "gamma",
                thresholds.Get(KnnLeidenClusterer.GammaKey(embedder.Id), KnnLeidenClusterer.DefaultGamma)));
        }
        return rows;
    }

    private static Dictionary<string, string> PredictedEvents(IEnumerable<NewsEvent> events) =>
        events.SelectMany(e => e.Articles.Select(a => (a.Id, e.Id))).ToDictionary(x => x.Item1, x => x.Item2);

    private async Task WriteArtifactAsync(IReadOnlyList<ExperimentResult> results, CancellationToken ct)
    {
        var dir = Path.Combine(paths.Artifacts, "experiments");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"{DateTimeOffset.Now:yyyyMMdd-HHmmss}.json");
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }), ct);
    }

    /// <summary>Обгортка матчера з фіксованим порогом для перебору сітки.</summary>
    private sealed class FixedThreshold(IEventMatcher inner, double threshold) : IEventMatcher
    {
        public string Id => inner.Id;
        public string DisplayName => inner.DisplayName;
        public bool IsAvailableFor(string embedderId) => true;
        public double Score(EventMatchFeatures features, string embedderId) => inner.Score(features, embedderId);
        public double ThresholdFor(string embedderId) => threshold;
    }
}
