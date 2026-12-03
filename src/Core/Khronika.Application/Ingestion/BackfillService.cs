using Khronika.Application.Ports;
using Microsoft.Extensions.Logging;

namespace Khronika.Application.Ingestion;

public sealed record BackfillSourceReport(string SourceName, int Snapshots, int Seen, int Added);

public sealed record BackfillReport(IReadOnlyList<BackfillSourceReport> Sources, int Added, TimeSpan Duration);

/// <summary>
/// Use case: заповнити історію за вікно (7 днів) з архівів стрічок, щоб періоди 24 год / 3 дні / 7 днів
/// мали сенс одразу, а не через тиждень збору. Ідемпотентний: дублікати за Url не додаються.
/// </summary>
public sealed class BackfillService(IArticleStore store, IFeedArchive archive, IClock clock, ILogger<BackfillService> logger)
{
    public async Task<BackfillReport> BackfillAsync(double days, IProgress<string>? progress, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        var to = clock.Now;
        var from = to.AddDays(-days);
        var reports = new List<BackfillSourceReport>();

        foreach (var source in (await store.GetSourcesAsync(ct)).Where(s => s.IsEnabled))
        {
            int snapshots = 0, seen = 0, added = 0;
            await foreach (var batch in archive.ReadHistoryAsync(source, from, to, ct))
            {
                snapshots++;
                foreach (var a in batch.Where(a => a.PublishedAt >= from && a.PublishedAt <= to))
                {
                    seen++;
                    if (await store.AddAsync(a, ct)) added++;
                }
                progress?.Report($"{source.Name}: знімків {snapshots}, нових статей {added}");
            }
            reports.Add(new BackfillSourceReport(source.Name, snapshots, seen, added));
            logger.LogInformation("Backfill {Source}: {Snapshots} snapshots, {Added} new articles", source.Name, snapshots, added);
        }

        return new BackfillReport(reports, reports.Sum(r => r.Added), DateTimeOffset.UtcNow - started);
    }
}
