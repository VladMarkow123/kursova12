using System.Diagnostics;
using Khronika.Application.Pipelines;
using Khronika.Domain.Evaluation;

namespace Khronika.Application.Evaluation;

/// <summary>Істина для статті: подія і тема (docs/04 §4.7).</summary>
public sealed record GoldLabel(string ArticleId, string EventKey, string TopicKey, string? SubtopicKey);

public sealed record MetricWithCi(double Value, double Low, double High);

public sealed record ExperimentResult
{
    public required string Id { get; init; }
    public required string PipelineId { get; init; }
    public required string PipelineName { get; init; }
    public required string EmbedderId { get; init; }
    public required string MatcherId { get; init; }
    public required string ClustererId { get; init; }
    public required string Dataset { get; init; }
    public required DateTimeOffset RanAt { get; init; }
    public required int Articles { get; init; }
    public required MetricWithCi EventBCubedF1 { get; init; }
    public required double EventBCubedPrecision { get; init; }
    public required double EventBCubedRecall { get; init; }
    public required double EventAri { get; init; }
    public required MetricWithCi TopicNmi { get; init; }
    public required double TopicBCubedF1 { get; init; }
    public required int PredictedEvents { get; init; }
    public required int GoldEvents { get; init; }
    public required int PredictedTopics { get; init; }
    public required int GoldTopics { get; init; }
    public required double NoiseShare { get; init; }
    public required double ArticlesPerSecond { get; init; }
    public required long TotalMs { get; init; }
    public required long PeakMemoryMb { get; init; }
    /// <summary>Якість на вручну розмічених парах (якщо є розмітка).</summary>
    public PairScore? AnnotatedPairs { get; init; }
    public string Machine { get; init; } = Environment.MachineName;
    public int ProcessorCount { get; init; } = Environment.ProcessorCount;
}

/// <summary>Порівняння конвеєрів на корпусі з істиною (docs/04 §4.9).</summary>
public sealed class ExperimentRunner(PipelineRunner runner)
{
    public async Task<(ExperimentResult Result, PipelineResult Output)> RunAsync(
        PipelineDefinition definition, Corpus corpus, IReadOnlyList<GoldLabel> gold, string dataset, CancellationToken ct)
    {
        GC.Collect();
        var before = Process.GetCurrentProcess().PeakWorkingSet64;
        var sw = Stopwatch.StartNew();
        var output = await runner.RunAsync(definition, corpus, previous: null, ct);
        sw.Stop();
        var peak = Math.Max(before, Process.GetCurrentProcess().PeakWorkingSet64);

        var goldByArticle = gold.ToDictionary(g => g.ArticleId);
        var predEvent = new Dictionary<string, string>();
        var predTopic = new Dictionary<string, string>();
        foreach (var ev in output.Events)
        {
            var topic = output.TopicOfEvent(ev.Id);
            foreach (var a in ev.Articles)
            {
                predEvent[a.Id] = ev.Id;
                predTopic[a.Id] = topic?.Id ?? ev.Id;
            }
        }

        var goldEvent = gold.ToDictionary(g => g.ArticleId, g => g.EventKey);
        var goldTopic = gold.ToDictionary(g => g.ArticleId, g => g.TopicKey);
        // Подія поза вікном тем: її статті не мають теми → оцінюємо теми лише на статтях вікна.
        var topicItems = predTopic.Keys.Where(goldByArticle.ContainsKey).ToHashSet();

        var bc = ClusteringMetrics.BCubed(predEvent, goldEvent);
        var bcCi = ClusteringMetrics.SubsampleCi(predEvent, goldEvent, (p, g) => ClusteringMetrics.BCubed(p, g).F1);
        var predTopicW = predTopic.Where(kv => topicItems.Contains(kv.Key)).ToDictionary();
        var goldTopicW = goldTopic.Where(kv => topicItems.Contains(kv.Key)).ToDictionary();
        var nmi = ClusteringMetrics.Nmi(predTopicW, goldTopicW);
        var nmiCi = ClusteringMetrics.SubsampleCi(predTopicW, goldTopicW, ClusteringMetrics.Nmi);

        var result = new ExperimentResult
        {
            Id = $"{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{definition.Id}",
            PipelineId = definition.Id,
            PipelineName = definition.Name,
            EmbedderId = definition.EmbedderId,
            MatcherId = definition.MatcherId,
            ClustererId = definition.ClustererId,
            Dataset = dataset,
            RanAt = DateTimeOffset.UtcNow,
            Articles = corpus.Articles.Count,
            EventBCubedF1 = new MetricWithCi(bc.F1, bcCi.Low, bcCi.High),
            EventBCubedPrecision = bc.Precision,
            EventBCubedRecall = bc.Recall,
            EventAri = ClusteringMetrics.Ari(predEvent, goldEvent),
            TopicNmi = new MetricWithCi(nmi, nmiCi.Low, nmiCi.High),
            TopicBCubedF1 = ClusteringMetrics.BCubed(predTopicW, goldTopicW).F1,
            PredictedEvents = output.Events.Count,
            GoldEvents = gold.Select(g => g.EventKey).Distinct().Count(),
            PredictedTopics = output.Topics.Count(t => !t.IsNoise),
            GoldTopics = gold.Select(g => g.TopicKey).Distinct().Count(),
            NoiseShare = output.Topics.Count == 0 ? 0 : (double)output.Topics.Count(t => t.IsNoise) / output.Topics.Count,
            ArticlesPerSecond = corpus.Articles.Count / Math.Max(0.001, sw.Elapsed.TotalSeconds),
            TotalMs = sw.ElapsedMilliseconds,
            PeakMemoryMb = peak / (1024 * 1024),
        };
        return (result, output);
    }
}
