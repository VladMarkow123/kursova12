using System.Collections.Concurrent;
using Khronika.Application.Pipelines;
using Khronika.Application.Ports;
using Microsoft.Extensions.Logging;

namespace Khronika.Application;

public sealed class PipelineOptions
{
    public string Active { get; set; } = "default";
    public List<PipelineDefinition> Definitions { get; set; } = [];

    /// <summary>У режимі лабораторії рахуються всі доступні конвеєри (дорожче).</summary>
    public bool LabMode { get; set; } = true;

    public static PipelineOptions Default() => new()
    {
        Active = "best",
        Definitions =
        [
            new("best", "Найкращий (A3+B3+C2)", "e5-uk-news-ft-v1", "lightgbm-pair-v1", "umap-hdbscan", "Дообучений e5, навчений класифікатор пар, HDBSCAN"),
            new("graph", "Графовий (A3+B3+C3)", "e5-uk-news-ft-v1", "lightgbm-pair-v1", "knn-leiden", "Дообучений e5, класифікатор пар, Leiden"),
            new("e5", "e5 базовий (A2+B2+C2)", "e5-small-int8", "cosine-time-decay", "umap-hdbscan", "Готовий e5 без дообучення"),
            new("e5-b3", "e5 + B3 (A2+B3+C2)", "e5-small-int8", "lightgbm-pair-v1", "umap-hdbscan", "Готовий e5, навчений класифікатор пар, HDBSCAN"),
            new("e5-graph", "e5 граф (A2+B3+C3)", "e5-small-int8", "lightgbm-pair-v1", "knn-leiden", "Готовий e5, навчений класифікатор пар, Leiden"),
            new("baseline-2025", "Хроніка 2025 (A2+B1+C1)", "e5-small-int8", "cosine-threshold", "greedy-centroid", "Відтворення алгоритму мобільної Хроніки"),
            new("classic", "Класичний (A1+B3+C2)", "tfidf-v1", "lightgbm-pair-v1", "umap-hdbscan", "TF-IDF + навчений класифікатор + HDBSCAN"),
            new("classic-leiden", "Класичний граф (A1+B2+C3)", "tfidf-v1", "cosine-time-decay", "knn-leiden", "TF-IDF + евристика часу + Leiden"),
            new("tfidf-baseline", "TF-IDF baseline (A1+B1+C1)", "tfidf-v1", "cosine-threshold", "greedy-centroid", "Найпростіша комбінація"),
        ],
    };
}

public sealed record AnalysisSnapshot(Corpus Corpus, IReadOnlyDictionary<string, PipelineResult> Results, string ActivePipelineId, DateTimeOffset BuiltAt)
{
    /// <summary>Чому активний саме цей конвеєр (<see cref="ActiveSource"/>).</summary>
    public string ActiveSource { get; init; } = Pipelines.ActiveSource.Config;

    public PipelineResult? Active => Results.GetValueOrDefault(ActivePipelineId);
}

/// <summary>
/// Перебудовує корпус і результати конвеєрів (профіль lite: усе в пам'яті процесу).
/// Активний конвеєр — перший доступний із налаштованого або з резервного списку.
/// </summary>
public sealed class AnalysisCoordinator(
    IArticleStore store,
    IClock clock,
    CorpusBuilder corpusBuilder,
    PipelineRunner runner,
    ComponentRegistry registry,
    PipelineOptions options,
    PipelineSettings settings,
    IExperimentStore experiments,
    IActivePipelineStore activeStore,
    ILogger<AnalysisCoordinator> logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, PipelineResult> _previous = new();
    private AnalysisSnapshot? _snapshot;

    public AnalysisSnapshot? Current => _snapshot;

    /// <summary>Коли відбудеться наступне автоматичне оновлення (встановлює воркер).</summary>
    public DateTimeOffset? NextScheduledAt { get; set; }

    public bool IsRebuilding => _gate.CurrentCount == 0;
    public event Action<AnalysisSnapshot>? Rebuilt;

    public IReadOnlyList<PipelineDefinition> Definitions => options.Definitions;

    /// <summary>Вибір користувача: null — за налаштуванням застосунку, "auto" — найкращий за експериментами, інакше Id.</summary>
    public string? SelectedChoice => activeStore.Get();

    /// <summary>Конвеєр, який за експериментами зараз був би обраний автоматично.</summary>
    public async Task<PipelineDefinition?> BestMeasuredAsync(CancellationToken ct) =>
        await BestMeasuredAsync(options.Definitions.Where(registry.IsAvailable).ToList(), ct);

    /// <summary>Змінити активний конвеєр сайту й перебудувати аналіз. null — повернути налаштування застосунку.</summary>
    public async Task<AnalysisSnapshot> SelectActiveAsync(string? choice, CancellationToken ct)
    {
        if (choice is not null && choice != ActivePipelineChoice.Auto &&
            !options.Definitions.Any(d => d.Id == choice && registry.IsAvailable(d)))
            throw new ArgumentException($"Конвеєр «{choice}» недоступний.", nameof(choice));
        activeStore.Set(choice);
        return await RebuildAsync(ct);
    }
    public bool IsAvailable(PipelineDefinition d) => registry.IsAvailable(d);

    public async Task<AnalysisSnapshot> RebuildAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            return await RebuildCoreAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Виконати роботу ексклюзивно щодо перебудови (лабораторія ділить з сайтом адаптери зі станом,
    /// напр. словник TF-IDF), після чого перебудувати знімок для сайту.
    /// </summary>
    public async Task<T> ExclusiveAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var result = await work();
            await RebuildCoreAsync(ct);
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<AnalysisSnapshot> RebuildCoreAsync(CancellationToken ct)
    {
        {
            var now = clock.Now;
            var articles = await store.GetPublishedBetweenAsync(now.AddDays(-settings.TopicWindowDays), now, ct);
            var sources = await store.GetSourcesAsync(ct);
            var corpus = corpusBuilder.Build(sources, articles, now);

            var available = options.Definitions.Where(registry.IsAvailable).ToList();
            var (active, activeSource) = ActivePipelineSelection.Choose(
                available, options.Active, activeStore.Get(), await BestMeasuredAsync(available, ct));
            var toRun = options.LabMode ? available : available.Where(d => d == active).ToList();

            var results = new Dictionary<string, PipelineResult>();
            foreach (var def in toRun)
            {
                var result = await runner.RunAsync(def, corpus, _previous.GetValueOrDefault(def.Id), ct);
                _previous[def.Id] = result;
                results[def.Id] = result;
                logger.LogInformation("Pipeline {Pipeline}: {Events} events, {Topics} topics in {Ms} ms",
                    def.Id, result.Events.Count, result.Topics.Count, result.Timings.TotalMs);
            }

            _snapshot = new AnalysisSnapshot(corpus, results, active?.Id ?? "", now) { ActiveSource = activeSource };
            Rebuilt?.Invoke(_snapshot);
            return _snapshot;
        }
    }

    public async Task<AnalysisSnapshot> EnsureBuiltAsync(CancellationToken ct)
    {
        if (_snapshot is not null) return _snapshot;
        await _gate.WaitAsync(ct);
        try
        {
            return _snapshot ?? await RebuildCoreAsync(ct);   // повторна перевірка після очікування
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Якщо налаштований конвеєр недоступний (немає моделі), активним стає найкращий за останніми
    /// експериментами «Лабораторії» (B³-F1 подій + NMI тем); без експериментів — перший доступний.
    /// </summary>
    private async Task<PipelineDefinition?> BestMeasuredAsync(IReadOnlyList<PipelineDefinition> available, CancellationToken ct)
    {
        var history = await experiments.GetAllAsync(ct);
        var latest = history.GroupBy(r => r.PipelineId).ToDictionary(g => g.Key, g => g.First());
        return available
            .OrderByDescending(d => latest.TryGetValue(d.Id, out var r) ? r.EventBCubedF1.Value + r.TopicNmi.Value : -1)
            .FirstOrDefault();
    }
}
