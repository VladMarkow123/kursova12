namespace Khronika.Domain;

/// <summary>RSS-стрічка медіа.</summary>
public sealed record Source(string Id, string Name, string FeedUrl, string SiteUrl, bool IsEnabled = true);

/// <summary>Один запис зі стрічки.</summary>
public sealed class Article
{
    public required string Id { get; init; }
    public required string SourceId { get; init; }
    public required string Url { get; init; }
    public required string Title { get; init; }
    public string Lead { get; init; } = "";
    public string? Body { get; set; }
    public string? ImageUrl { get; init; }
    public required DateTimeOffset PublishedAt { get; init; }
    public DateTimeOffset FetchedAt { get; init; }

    /// <summary>Ідентифікатор публікації (групи передруків). Null — ще не визначено.</summary>
    public string? PublicationId { get; set; }

    /// <summary>Текст для моделей: заголовок + лід.</summary>
    public string AnalysisText => string.IsNullOrWhiteSpace(Lead) ? Title : $"{Title}. {Lead}";
}

/// <summary>Група майже ідентичних статей: оригінал + передруки.</summary>
public sealed class Publication
{
    public required string Id { get; init; }
    public required Article Origin { get; set; }
    public List<Article> Articles { get; } = [];
    public int Weight => Articles.Count;

    /// <summary>Інваріант 2: оригінал — найраніша стаття (за рівності — найраніше отримана).</summary>
    public void Add(Article article)
    {
        if (Articles.Any(a => a.Id == article.Id)) return;
        Articles.Add(article);
        article.PublicationId = Id;
        if (IsEarlier(article, Origin)) Origin = article;
    }

    internal static bool IsEarlier(Article a, Article b) =>
        a.PublishedAt < b.PublishedAt || (a.PublishedAt == b.PublishedAt && a.FetchedAt < b.FetchedAt);

    public static Publication StartWith(Article origin)
    {
        var p = new Publication { Id = origin.Id, Origin = origin };
        p.Add(origin);
        return p;
    }
}

public enum EntityType { Person, Organization, Location, Misc }

public sealed record EntityMention(string Surface, string Normalized, EntityType Type);
