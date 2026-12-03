using Microsoft.EntityFrameworkCore;

namespace Khronika.Adapters.Persistence.Sqlite;

internal sealed class SourceRow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string FeedUrl { get; set; } = "";
    public string SiteUrl { get; set; } = "";
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset? LastSuccessAt { get; set; }
    public DateTimeOffset? LastAttemptAt { get; set; }
    public string? LastError { get; set; }
}

internal sealed class ArticleRow
{
    public string Id { get; set; } = "";
    public string SourceId { get; set; } = "";
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Lead { get; set; } = "";
    public string? Body { get; set; }
    public string? ImageUrl { get; set; }
    public long PublishedAtTicks { get; set; }      // UTC ticks: SQLite не вміє сортувати DateTimeOffset
    public int PublishedOffsetMinutes { get; set; }
    public long FetchedAtTicks { get; set; }
}

internal sealed class AnnotationRow
{
    public string ArticleAId { get; set; } = "";
    public string ArticleBId { get; set; } = "";
    public int Label { get; set; }
    public DateTimeOffset AnnotatedAt { get; set; }
}

internal sealed class ExperimentRow
{
    public string Id { get; set; } = "";
    public string PipelineId { get; set; } = "";
    public string Dataset { get; set; } = "";
    public long RanAtTicks { get; set; }
    public string Json { get; set; } = "";
}

internal sealed class EmbeddingRow
{
    public string EmbedderId { get; set; } = "";
    public string ArticleId { get; set; } = "";
    public byte[] Vector { get; set; } = [];
}

public sealed class KhronikaDbContext(DbContextOptions<KhronikaDbContext> options) : DbContext(options)
{
    internal DbSet<SourceRow> Sources => Set<SourceRow>();
    internal DbSet<ArticleRow> Articles => Set<ArticleRow>();
    internal DbSet<AnnotationRow> Annotations => Set<AnnotationRow>();
    internal DbSet<ExperimentRow> Experiments => Set<ExperimentRow>();
    internal DbSet<EmbeddingRow> Embeddings => Set<EmbeddingRow>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<SourceRow>(e => { e.ToTable("Source"); e.HasKey(x => x.Id); });
        b.Entity<ArticleRow>(e =>
        {
            e.ToTable("Article");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Url).IsUnique();           // інваріант 1
            e.HasIndex(x => x.PublishedAtTicks);
            e.HasIndex(x => x.SourceId);
        });
        b.Entity<AnnotationRow>(e => { e.ToTable("AnnotationPair"); e.HasKey(x => new { x.ArticleAId, x.ArticleBId }); });
        b.Entity<ExperimentRow>(e => { e.ToTable("ExperimentRun"); e.HasKey(x => x.Id); });
        b.Entity<EmbeddingRow>(e => { e.ToTable("ArticleEmbedding"); e.HasKey(x => new { x.EmbedderId, x.ArticleId }); });
    }
}
