using Khronika.Application.Ports;
using Khronika.Domain;

namespace Khronika.Application.Pipelines;

/// <summary>Крок 0 і збагачення, спільні для всіх конвеєрів: передруки, сутності, тональність.</summary>
public sealed class CorpusBuilder(IDuplicateDetector dedup, IEntityExtractor entities, ISentimentModel sentiment)
{
    public Corpus Build(IReadOnlyList<Source> sources, IEnumerable<Article> articles, DateTimeOffset now)
    {
        var ordered = articles
            .Where(a => a.PublishedAt <= now)
            .OrderBy(a => a.PublishedAt).ThenBy(a => a.FetchedAt).ThenBy(a => a.Id, StringComparer.Ordinal)
            .ToList();

        dedup.Reset();
        var publications = new Dictionary<string, Publication>();
        var pubOfArticle = new Dictionary<string, string>();
        foreach (var article in ordered)
        {
            var original = dedup.FindDuplicateOf(article);
            if (original is not null && pubOfArticle.TryGetValue(original, out var pubId))
            {
                publications[pubId].Add(article);
                pubOfArticle[article.Id] = pubId;
            }
            else
            {
                var p = Publication.StartWith(article);
                publications[p.Id] = p;
                pubOfArticle[article.Id] = p.Id;
            }
            dedup.Index(article);
        }

        return new Corpus
        {
            Sources = sources,
            Articles = ordered,
            Publications = publications.Values.OrderBy(p => p.Origin.PublishedAt).ToList(),
            Entities = ordered.ToDictionary(a => a.Id, a => entities.Extract(a.AnalysisText)),
            Sentiment = ordered.ToDictionary(a => a.Id, a => sentiment.Predict(a.AnalysisText)),
            Now = now,
        };
    }
}
