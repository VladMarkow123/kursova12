using Khronika.Application.Ingestion;
using Khronika.Application.Pipelines;
using Khronika.Application.Ports;
using Microsoft.Extensions.Logging;

namespace Khronika.Application;

public sealed record RefreshReport(int Deleted, FetchReport? Fetched, int Topics, TimeSpan Duration);

/// <summary>
/// Цикл оновлення (кожні 30 хв або кнопкою): [збір RSS] → видалення старшого за вікно → перерахунок подій і тем.
/// Розмічені вручну статті не видаляються — інакше датасет курсової втратить тексти.
/// </summary>
public sealed class RefreshService(
    AnalysisCoordinator coordinator,
    IArticleStore store,
    IAnnotationStore annotations,
    IngestionService ingestion,
    IClock clock,
    PipelineSettings settings,
    ILogger<RefreshService> logger)
{
    public async Task<RefreshReport> RefreshAsync(bool fetch, Func<Task>? waitForProcessing, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        FetchReport? fetched = null;
        if (fetch)
        {
            fetched = await ingestion.FetchAllAsync(ct);
            if (waitForProcessing is not null) await waitForProcessing();
        }

        var keep = (await annotations.GetAllAsync(ct)).SelectMany(p => new[] { p.ArticleAId, p.ArticleBId }).ToHashSet();
        var deleted = await store.DeleteOlderThanAsync(clock.Now.AddDays(-settings.TopicWindowDays), keep, ct);

        var snapshot = await coordinator.RebuildAsync(ct);
        var report = new RefreshReport(deleted, fetched, snapshot.Active?.Topics.Count(t => !t.IsNoise) ?? 0, DateTimeOffset.UtcNow - started);
        logger.LogInformation("Refresh: deleted {Deleted} old articles, {Topics} topics, {Ms} ms", deleted, report.Topics, (int)report.Duration.TotalMilliseconds);
        return report;
    }
}
