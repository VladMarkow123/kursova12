using Khronika.Application.Ports;
using Khronika.Domain;
using Microsoft.Extensions.Logging;

namespace Khronika.Application.Ingestion;

/// <summary>Повідомлення шини (docs/03 §3.4).</summary>
public sealed record ArticleFetched(Article Article, DateTimeOffset OccurredAt);

public sealed record FetchReport(int Sources, int Succeeded, int Articles);

/// <summary>Use case FetchSources: читає всі ввімкнені стрічки й публікує ArticleFetched.</summary>
public sealed class IngestionService(
    IArticleStore store, IFeedReader reader, IMessageBus bus, IClock clock, ILogger<IngestionService> logger)
{
    public async Task<FetchReport> FetchAllAsync(CancellationToken ct)
    {
        var sources = (await store.GetSourcesAsync(ct)).Where(s => s.IsEnabled).ToList();
        int ok = 0, total = 0;
        foreach (var source in sources)
        {
            try
            {
                var items = await reader.ReadAsync(source, ct);
                foreach (var a in items) await bus.PublishAsync(new ArticleFetched(a, clock.Now), ct);
                await store.RecordFetchAsync(source.Id, clock.Now, ok: true, null, items.Count, ct);
                ok++;
                total += items.Count;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Feed {Source} failed: {Error}", source.Name, ex.Message);
                await store.RecordFetchAsync(source.Id, clock.Now, ok: false, ex.Message, 0, ct);
            }
        }
        return new FetchReport(sources.Count, ok, total);
    }
}

/// <summary>Use case ProcessArticle: (опційно) повний текст, картинка зі сторінки → збереження. Ідемпотентний за Url.</summary>
public sealed class ArticleProcessor(IArticleStore store, IContentExtractor extractor, bool extractFullText, bool fetchMissingImages)
{
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);

    public async Task<bool> ProcessAsync(ArticleFetched message, CancellationToken ct)
    {
        var article = message.Article;
        // Сторінку відкриваємо лише для нових статей (стрічка повторює ті самі записи кожні 15 хв).
        var isNew = _known.Add(article.Url);
        if (isNew && extractFullText && article.Body is null)
            article.Body = await extractor.ExtractAsync(article.Url, ct);
        if (isNew && fetchMissingImages && article.ImageUrl is null)
            article = WithImage(article, await extractor.ExtractImageAsync(article.Url, ct));
        return await store.AddAsync(article, ct);
    }

    private static Domain.Article WithImage(Domain.Article a, string? image) => image is null ? a : new Domain.Article
    {
        Id = a.Id, SourceId = a.SourceId, Url = a.Url, Title = a.Title, Lead = a.Lead, Body = a.Body,
        PublishedAt = a.PublishedAt, FetchedAt = a.FetchedAt, PublicationId = a.PublicationId, ImageUrl = image,
    };
}
