using System.Runtime.CompilerServices;
using Khronika.Adapters.Feeds;
using Khronika.Adapters.Persistence.Sqlite;
using Khronika.Application.Ingestion;
using Khronika.Application.Ports;
using Khronika.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Khronika.Adapters.Tests;

public class BackfillTests
{
    [Fact]
    public void Snapshots_are_thinned_to_one_per_step()
    {
        string[] stamps = ["20261020000000", "20261020010000", "20261020035959", "20261020040000", "20261020090000", "bad"];
        WaybackFeedArchive.Thin(stamps, TimeSpan.FromHours(4))
            .ShouldBe(["20261020000000", "20261020040000", "20261020090000"]);
    }

    [Theory]
    [InlineData("<meta property=\"og:image\" content=\"https://img.example/a.jpg\" />", "https://img.example/a.jpg")]
    [InlineData("<meta content=\"https://img.example/b.png\" property=\"og:image\">", "https://img.example/b.png")]
    [InlineData("<meta name=\"twitter:image\" content=\"https://img.example/c.webp\">", "https://img.example/c.webp")]
    [InlineData("<meta property=\"og:title\" content=\"Заголовок\">", null)]
    public void Og_image_is_read_from_page_head(string html, string? expected) =>
        SmartReaderExtractor.OgImage(html).ShouldBe(expected);

    private sealed class FakeArchive(params IReadOnlyList<Article>[] batches) : IFeedArchive
    {
        public async IAsyncEnumerable<IReadOnlyList<Article>> ReadHistoryAsync(
            Source source, DateTimeOffset from, DateTimeOffset to, [EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var b in batches) { await Task.Yield(); yield return b; }
        }
    }

    private sealed class Clock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now => now;
    }

    [Fact]
    public async Task Backfill_adds_only_articles_inside_window_and_skips_duplicates()
    {
        var now = new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.Zero);
        Article A(string id, double daysAgo) => new()
        {
            Id = id, SourceId = "s", Url = $"https://x.example/{id}", Title = id, PublishedAt = now.AddDays(-daysAgo),
        };

        var path = Path.Combine(Path.GetTempPath(), $"khronika-{Guid.NewGuid():N}.db");
        var sp = new ServiceCollection().AddSqlitePersistence(path).BuildServiceProvider();
        await sp.InitializeDatabaseAsync();
        var store = sp.GetRequiredService<IArticleStore>();
        await store.UpsertSourceAsync(new Source("s", "Джерело", "https://x.example/rss", "https://x.example"), CancellationToken.None);

        // два знімки з перетином + одна стаття поза вікном (9 днів тому)
        var archive = new FakeArchive([A("a", 1), A("b", 2)], [A("b", 2), A("c", 6), A("old", 9)]);
        var service = new BackfillService(store, archive, new Clock(now), NullLogger<BackfillService>.Instance);

        var report = await service.BackfillAsync(7, null, CancellationToken.None);

        report.Added.ShouldBe(3);
        report.Sources.Single().Snapshots.ShouldBe(2);
        (await store.GetPublishedBetweenAsync(now.AddDays(-30), now, CancellationToken.None))
            .Select(a => a.Id).ShouldBe(["c", "b", "a"], ignoreOrder: true);

        (await service.BackfillAsync(7, null, CancellationToken.None)).Added.ShouldBe(0);   // повторний запуск — нічого нового
    }
}
