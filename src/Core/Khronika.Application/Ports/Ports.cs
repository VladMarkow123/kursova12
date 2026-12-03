using Khronika.Domain;

namespace Khronika.Application.Ports;

// ── Час ─────────────────────────────────────────────────────────────────────

public interface IClock
{
    DateTimeOffset Now { get; }
}

// ── Джерела і тексти ────────────────────────────────────────────────────────

public interface IFeedReader
{
    Task<IReadOnlyList<Article>> ReadAsync(Source source, CancellationToken ct);
}

/// <summary>Історія стрічки за проміжок (архівні знімки, посторінковий RSS) — для заповнення тижневого вікна.</summary>
public interface IFeedArchive
{
    IAsyncEnumerable<IReadOnlyList<Article>> ReadHistoryAsync(Source source, DateTimeOffset from, DateTimeOffset to, CancellationToken ct);
}

public interface IContentExtractor
{
    Task<string?> ExtractAsync(string url, CancellationToken ct);

    /// <summary>Картинка сторінки (og:image / twitter:image) — для джерел, що не дають її в RSS.</summary>
    Task<string?> ExtractImageAsync(string url, CancellationToken ct);
}

/// <summary>Склейка передруків (крок 0).</summary>
public interface IDuplicateDetector
{
    /// <summary>Повертає Id статті, передруком якої є <paramref name="article"/>, або null.</summary>
    string? FindDuplicateOf(Article article);
    void Index(Article article);
    void Reset();
}

// ── Представлення тексту (A1/A2/A3) ─────────────────────────────────────────

public interface ITextEmbedder
{
    string Id { get; }
    string DisplayName { get; }
    bool IsAvailable { get; }

    /// <summary>Підготовка на корпусі (TF-IDF будує словник; нейромоделі — no-op).</summary>
    Task PrepareAsync(IReadOnlyList<string> corpus, CancellationToken ct) => Task.CompletedTask;

    Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct);
}

// ── Рішення «одна подія?» (B1/B2/B3) ────────────────────────────────────────

public interface IEventMatcher
{
    string Id { get; }
    string DisplayName { get; }

    /// <summary>Пороги та навчені моделі залежать від представлення (шкали схожості TF-IDF і e5 різні).</summary>
    bool IsAvailableFor(string embedderId);

    /// <summary>Оцінка «стаття належить події». Приєднання, якщо Score ≥ ThresholdFor(embedder).</summary>
    double Score(EventMatchFeatures features, string embedderId);
    double ThresholdFor(string embedderId);
}

/// <summary>Пороги, підібрані на dev-частині (Lab.Cli tune), з розумними значеннями за замовчуванням.</summary>
public interface IThresholdStore
{
    double Get(string key, double fallback);
    void Set(string key, double value);
}

/// <summary>Ознаки пари «публікація — кандидат-подія» (docs/04 §4.4).</summary>
public sealed record EventMatchFeatures(
    double CosCentroid,
    double CosMaxMember,
    double CosOrigin,
    double EntityJaccardPerson,
    double EntityJaccardOrganization,
    double EntityJaccardLocation,
    double NumbersOverlap,
    double HoursToLast,
    double HoursToFirst,
    double EventSizeLog,
    double EventSourceCount,
    double SameSourceInEvent,
    double TitleTokenJaccard)
{
    public float[] ToVector() =>
    [
        (float)CosCentroid, (float)CosMaxMember, (float)CosOrigin,
        (float)EntityJaccardPerson, (float)EntityJaccardOrganization, (float)EntityJaccardLocation,
        (float)NumbersOverlap, (float)HoursToLast, (float)HoursToFirst,
        (float)EventSizeLog, (float)EventSourceCount, (float)SameSourceInEvent, (float)TitleTokenJaccard,
    ];

    public static readonly string[] Names =
    [
        "cos_centroid", "cos_max_member", "cos_origin",
        "entity_jaccard_per", "entity_jaccard_org", "entity_jaccard_loc",
        "numbers_overlap", "dt_hours_to_last", "dt_hours_to_first",
        "event_size_log", "event_source_count", "same_source_in_event", "title_token_jaccard",
    ];
}

/// <summary>Навчання класифікатора пар (B3).</summary>
public interface IMatcherTrainer
{
    MatcherTrainingReport Train(IReadOnlyList<(EventMatchFeatures Features, bool SameEvent)> samples, string outputPath, int seed);
}

public sealed record MatcherTrainingReport(
    int Samples, int Positives, double TrainAuc, double ValidationAuc, double ValidationF1,
    double BestThreshold, IReadOnlyList<FeatureWeight> FeatureImportance);

/// <summary>Частка ознаки у сумарному gain моделі. Record, а не кортеж: кортежі не серіалізуються в JSON звіту.</summary>
public sealed record FeatureWeight(string Feature, double Importance);

// ── Групування подій у теми (C1/C2/C3) ─────────────────────────────────────

public interface ITopicClusterer
{
    string Id { get; }
    string DisplayName { get; }

    /// <summary>Мітки кластерів для кожної точки; -1 — шум.</summary>
    int[] Cluster(IReadOnlyList<float[]> points, IReadOnlyList<double> weights, ClusteringOptions options);
}

/// <summary>Level 0 — теми; Level 1 — підтеми всередині теми (суворіші параметри).</summary>
/// <param name="EmbedderId">Подання, у якому задано вектори: параметри, що залежать від шкали схожості, підбираються окремо для кожного.</param>
public sealed record ClusteringOptions(int Level = 0, int Seed = 42, string EmbedderId = "");

// ── Збагачення ──────────────────────────────────────────────────────────────

public interface ISentimentModel
{
    string Id { get; }

    /// <summary>Тональність [-1; 1].</summary>
    float Predict(string text);
}

public interface IEntityExtractor
{
    IReadOnlyList<EntityMention> Extract(string text);
}

public sealed record TopicLabel(string Title, IReadOnlyList<string> Keywords);

public interface ITopicLabeler
{
    TopicLabel Label(IReadOnlyList<Article> members, IReadOnlyList<Article> background, IReadOnlyList<EntityMention> entities);
}

// ── Сховища ─────────────────────────────────────────────────────────────────

public interface IArticleStore
{
    Task<bool> AddAsync(Article article, CancellationToken ct);
    Task<IReadOnlyList<Article>> GetPublishedBetweenAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct);
    Task<int> CountAsync(CancellationToken ct);
    Task<IReadOnlyList<Source>> GetSourcesAsync(CancellationToken ct);
    Task UpsertSourceAsync(Source source, CancellationToken ct);
    Task RecordFetchAsync(string sourceId, DateTimeOffset at, bool ok, string? error, int newArticles, CancellationToken ct);
    Task<IReadOnlyList<FeedHealth>> GetFeedHealthAsync(CancellationToken ct);

    /// <summary>Ковзне вікно: видалити статті, опубліковані раніше за cutoff (крім keep), разом з ембедінгами.</summary>
    Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff, IReadOnlySet<string> keep, CancellationToken ct);
}

public sealed record FeedHealth(string SourceId, DateTimeOffset? LastSuccessAt, DateTimeOffset? LastAttemptAt, string? LastError, int ArticlesTotal);

public enum PairLabel { Same, Different, Unsure }

public sealed record AnnotationPair(string ArticleAId, string ArticleBId, PairLabel Label, DateTimeOffset AnnotatedAt);

public interface IAnnotationStore
{
    Task SaveAsync(AnnotationPair pair, CancellationToken ct);
    Task DeleteAsync(string articleAId, string articleBId, CancellationToken ct);
    Task<IReadOnlyList<AnnotationPair>> GetAllAsync(CancellationToken ct);
}

public interface IExperimentStore
{
    Task SaveAsync(Evaluation.ExperimentResult result, CancellationToken ct);
    Task<IReadOnlyList<Evaluation.ExperimentResult>> GetAllAsync(CancellationToken ct);
}

/// <summary>
/// Вибір активного конвеєра для сайту. null — за налаштуванням застосунку (<c>Pipelines:Active</c>);
/// <see cref="ActivePipelineChoice.Auto"/> — найкращий за останніми експериментами; інакше — Id конвеєра.
/// </summary>
public interface IActivePipelineStore
{
    string? Get();
    void Set(string? choice);
}

public static class ActivePipelineChoice
{
    public const string Auto = "auto";
}

/// <summary>Кеш ембедінгів (A-моделі дорогі; кожна стаття рахується один раз).</summary>
public interface IEmbeddingCache
{
    bool TryGet(string embedderId, string articleId, out float[] vector);
    void Set(string embedderId, string articleId, float[] vector);
}

// ── Шина повідомлень ────────────────────────────────────────────────────────

public interface IMessageBus
{
    ValueTask PublishAsync<T>(T message, CancellationToken ct) where T : notnull;
    IAsyncEnumerable<T> SubscribeAsync<T>(CancellationToken ct) where T : notnull;
}
