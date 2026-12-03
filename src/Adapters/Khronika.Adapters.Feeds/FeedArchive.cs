using System.Runtime.CompilerServices;
using System.Text.Json;
using Khronika.Application.Ports;
using Khronika.Domain;

namespace Khronika.Adapters.Feeds;

/// <summary>
/// Історія стрічок, якої вже немає в живому RSS (ADR-020):
/// 1) знімки тієї самої стрічки у Wayback Machine (CDX API) — приблизно один на <see cref="SnapshotStep"/>;
/// 2) посторінковий RSS WordPress (<c>/feed/?paged=N</c>) — доки статті не стануть старшими за межу.
/// Запити ввічливі: пауза між ними, обмежена кількість знімків.
/// </summary>
public sealed class WaybackFeedArchive(IHttpClientFactory httpFactory) : IFeedArchive
{
    public static readonly TimeSpan SnapshotStep = TimeSpan.FromHours(4);
    public static readonly TimeSpan Politeness = TimeSpan.FromMilliseconds(700);
    public const int MaxWordPressPages = 60;

    public async IAsyncEnumerable<IReadOnlyList<Article>> ReadHistoryAsync(
        Source source, DateTimeOffset from, DateTimeOffset to, [EnumeratorCancellation] CancellationToken ct)
    {
        var http = httpFactory.CreateClient("archive");

        foreach (var timestamp in await SnapshotsAsync(http, source.FeedUrl, from, to, ct))
        {
            var items = await TryParseAsync(http, $"https://web.archive.org/web/{timestamp}id_/{source.FeedUrl}", source, ct);
            if (items.Count > 0) yield return items;
            await Task.Delay(Politeness, ct);
        }

        if (!source.FeedUrl.TrimEnd('/').EndsWith("/feed", StringComparison.OrdinalIgnoreCase)) yield break;
        for (var page = 2; page <= MaxWordPressPages; page++)
        {
            var items = await TryParseAsync(http, $"{source.FeedUrl.TrimEnd('/')}/?paged={page}", source, ct);
            if (items.Count == 0) yield break;
            yield return items;
            if (items.Min(a => a.PublishedAt) < from) yield break;
            await Task.Delay(Politeness, ct);
        }
    }

    /// <summary>Знімки з кодом 200 у [from; to], проріджені до одного на SnapshotStep.</summary>
    internal static async Task<IReadOnlyList<string>> SnapshotsAsync(HttpClient http, string feedUrl, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var url = $"https://web.archive.org/cdx/search/cdx?url={Uri.EscapeDataString(feedUrl)}" +
                  $"&from={from.UtcDateTime:yyyyMMddHHmm}&to={to.UtcDateTime:yyyyMMddHHmm}&filter=statuscode:200&fl=timestamp&output=json";
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync(url, ct));
            var stamps = doc.RootElement.EnumerateArray().Skip(1).Select(r => r[0].GetString()!).ToList();
            return Thin(stamps, SnapshotStep);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return [];
        }
    }

    internal static IReadOnlyList<string> Thin(IEnumerable<string> timestamps, TimeSpan step)
    {
        var result = new List<string>();
        DateTime? last = null;
        foreach (var ts in timestamps.Order(StringComparer.Ordinal))
        {
            if (!DateTime.TryParseExact(ts, "yyyyMMddHHmmss", null, System.Globalization.DateTimeStyles.AssumeUniversal, out var t)) continue;
            if (last is { } l && t - l < step) continue;
            result.Add(ts);
            last = t;
        }
        return result;
    }

    private static async Task<IReadOnlyList<Article>> TryParseAsync(HttpClient http, string url, Source source, CancellationToken ct)
    {
        try
        {
            var xml = await http.GetStringAsync(url, ct);
            // FetchedAt = час публікації: стаття «отримана» тоді, коли була в стрічці
            return RssFeedReader.Parse(xml, source, DateTimeOffset.UtcNow)
                .Select(a => new Article
                {
                    Id = a.Id, SourceId = a.SourceId, Url = a.Url, Title = a.Title, Lead = a.Lead,
                    ImageUrl = a.ImageUrl, PublishedAt = a.PublishedAt, FetchedAt = a.PublishedAt,
                })
                .ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return [];
        }
    }
}
