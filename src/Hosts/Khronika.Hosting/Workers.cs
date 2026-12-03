using Khronika.Adapters.Messaging;
using Khronika.Adapters.Persistence.Sqlite;
using Khronika.Application;
using Khronika.Application.Ingestion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Khronika.Hosting;

/// <summary>Ініціалізація БД, сідінг і перша побудова аналізу при старті.</summary>
public sealed class StartupWorker(IServiceProvider sp, DataSeeder seeder, AnalysisCoordinator coordinator, ILogger<StartupWorker> logger)
    : BackgroundService
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Ready => _ready.Task;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await sp.InitializeDatabaseAsync(stoppingToken);
            await seeder.SeedAsync(stoppingToken);
            await coordinator.RebuildAsync(stoppingToken);
            _ready.TrySetResult();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Startup failed");
            _ready.TrySetException(ex);
        }
    }
}

/// <summary>
/// Періодичне оновлення (кожні RefreshMinutes, за замовчуванням 30 хв): очищення старшого за 7 днів
/// і перерахунок усіх кластерів. Збір RSS іде окремим воркером частіше (FetchMinutes).
/// </summary>
public sealed class AnalysisWorker(RefreshService refresh, AnalysisCoordinator coordinator, StartupWorker startup, KhronikaOptions options, ILogger<AnalysisWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await startup.Ready;
        var interval = TimeSpan.FromMinutes(Math.Max(1, options.RefreshMinutes));
        coordinator.NextScheduledAt = DateTimeOffset.Now + interval;
        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await refresh.RefreshAsync(fetch: false, waitForProcessing: null, stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Scheduled refresh failed"); }
            coordinator.NextScheduledAt = DateTimeOffset.Now + interval;
        }
    }
}

/// <summary>Оновлення кнопкою: у режимі rss спершу забирає свіжі стрічки й чекає їх обробки.</summary>
public sealed class ManualRefresh(RefreshService refresh, InMemoryBus bus, KhronikaOptions options)
{
    public Task<RefreshReport> RunAsync(CancellationToken ct) =>
        refresh.RefreshAsync(options.DataSource == DataSourceMode.Rss, WaitForBusAsync, ct);

    private async Task WaitForBusAsync()
    {
        for (var i = 0; i < 60 && bus.Pending<ArticleFetched>() > 0; i++) await Task.Delay(250);
        await Task.Delay(300);   // останнє повідомлення могло бути взяте, але ще не збережене
    }
}

/// <summary>Збір RSS за розкладом (лише режим rss).</summary>
public sealed class IngestionWorker(IngestionService ingestion, StartupWorker startup, KhronikaOptions options, ILogger<IngestionWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.DataSource != DataSourceMode.Rss) return;
        await startup.Ready;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, options.FetchMinutes)));
        do
        {
            try
            {
                var r = await ingestion.FetchAllAsync(stoppingToken);
                logger.LogInformation("Fetched {Articles} items from {Ok}/{Total} sources", r.Articles, r.Succeeded, r.Sources);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Fetch failed"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>Споживач шини: ArticleFetched → (повний текст) → збереження.</summary>
public sealed class ProcessingWorker(InMemoryBus bus, ArticleProcessor processor, ILogger<ProcessingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in bus.SubscribeAsync<ArticleFetched>(stoppingToken))
        {
            try { await processor.ProcessAsync(message, stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning("Processing {Url} failed: {Error}", message.Article.Url, ex.Message); }
        }
    }
}

public static class WorkerRegistration
{
    public static IServiceCollection AddKhronikaWorkers(this IServiceCollection services)
    {
        services.AddSingleton<StartupWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<StartupWorker>());
        services.AddHostedService<AnalysisWorker>();
        services.AddHostedService<IngestionWorker>();
        services.AddHostedService<ProcessingWorker>();
        return services;
    }
}

internal static class Unused
{
    // гарантує посилання на збірку SQLite-адаптера для InitializeDatabaseAsync
    public static Type Marker => typeof(SqliteArticleStore);
}
