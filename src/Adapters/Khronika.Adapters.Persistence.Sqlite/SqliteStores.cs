using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using Khronika.Application.Evaluation;
using Khronika.Application.Ports;
using Khronika.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Khronika.Adapters.Persistence.Sqlite;

public static class SqlitePersistence
{
    public static IServiceCollection AddSqlitePersistence(this IServiceCollection services, string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        services.AddDbContextFactory<KhronikaDbContext>(o => o.UseSqlite($"Data Source={databasePath};Cache=Shared"));
        services.AddSingleton<SqliteArticleStore>();
        services.AddSingleton<IArticleStore>(sp => sp.GetRequiredService<SqliteArticleStore>());
        services.AddSingleton<IAnnotationStore, SqliteAnnotationStore>();
        services.AddSingleton<IExperimentStore, SqliteExperimentStore>();
        services.AddSingleton<IEmbeddingCache, SqliteEmbeddingCache>();
        return services;
    }

    /// <summary>Створює схему та вмикає WAL (кілька читачів + один записувач).</summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider sp, CancellationToken ct = default)
    {
        var factory = sp.GetRequiredService<IDbContextFactory<KhronikaDbContext>>();
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
    }
}

public sealed class SqliteArticleStore(IDbContextFactory<KhronikaDbContext> factory) : IArticleStore
{
    public async Task<bool> AddAsync(Article article, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var existing = await db.Articles.FirstOrDefaultAsync(a => a.Url == article.Url || a.Id == article.Id, ct);
        if (existing is not null)
        {
            // інваріант 1: повтор — no-op; виняток — дозаповнення картинки, якої раніше не було
            if (existing.ImageUrl is null && article.ImageUrl is not null)
            {
                existing.ImageUrl = article.ImageUrl;
                await db.SaveChangesAsync(ct);
            }
            return false;
        }
        db.Articles.Add(ToRow(article));
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Пакетне додавання (сідінг фікстур, імпорт JSONL). Повертає кількість нових.</summary>
    public async Task<int> AddRangeAsync(IEnumerable<Article> articles, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var urls = (await db.Articles.Select(a => a.Url).ToListAsync(ct)).ToHashSet();
        var rows = articles.Where(a => urls.Add(a.Url)).Select(ToRow).ToList();
        db.Articles.AddRange(rows);
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }

    public async Task<IReadOnlyList<Article>> GetPublishedBetweenAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var f = from.UtcTicks;
        var t = to.UtcTicks;
        var rows = await db.Articles.AsNoTracking()
            .Where(a => a.PublishedAtTicks >= f && a.PublishedAtTicks <= t)
            .OrderBy(a => a.PublishedAtTicks)
            .ToListAsync(ct);
        return rows.Select(FromRow).ToList();
    }

    public async Task<int> CountAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Articles.CountAsync(ct);
    }

    public async Task<IReadOnlyList<Source>> GetSourcesAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await db.Sources.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct))
            .Select(s => new Source(s.Id, s.Name, s.FeedUrl, s.SiteUrl, s.IsEnabled)).ToList();
    }

    public async Task UpsertSourceAsync(Source source, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await db.Sources.FindAsync([source.Id], ct);
        if (row is null) db.Sources.Add(row = new SourceRow { Id = source.Id });
        row.Name = source.Name;
        row.FeedUrl = source.FeedUrl;
        row.SiteUrl = source.SiteUrl;
        row.IsEnabled = source.IsEnabled;
        await db.SaveChangesAsync(ct);
    }

    public async Task RecordFetchAsync(string sourceId, DateTimeOffset at, bool ok, string? error, int newArticles, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await db.Sources.FindAsync([sourceId], ct);
        if (row is null) return;
        row.LastAttemptAt = at;
        if (ok) { row.LastSuccessAt = at; row.LastError = null; }
        else row.LastError = error;
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<FeedHealth>> GetFeedHealthAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var counts = await db.Articles.GroupBy(a => a.SourceId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return (await db.Sources.AsNoTracking().ToListAsync(ct))
            .Select(s => new FeedHealth(s.Id, s.LastSuccessAt, s.LastAttemptAt, s.LastError, counts.GetValueOrDefault(s.Id)))
            .ToList();
    }

    public async Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff, IReadOnlySet<string> keep, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var ticks = cutoff.UtcTicks;
        var ids = (await db.Articles.Where(a => a.PublishedAtTicks < ticks).Select(a => a.Id).ToListAsync(ct))
            .Where(id => !keep.Contains(id)).ToList();
        foreach (var chunk in ids.Chunk(500))
        {
            await db.Embeddings.Where(e => chunk.Contains(e.ArticleId)).ExecuteDeleteAsync(ct);
            await db.Articles.Where(a => chunk.Contains(a.Id)).ExecuteDeleteAsync(ct);
        }
        return ids.Count;
    }

    private static ArticleRow ToRow(Article a) => new()
    {
        Id = a.Id, SourceId = a.SourceId, Url = a.Url, Title = a.Title, Lead = a.Lead, Body = a.Body, ImageUrl = a.ImageUrl,
        PublishedAtTicks = a.PublishedAt.UtcTicks, PublishedOffsetMinutes = (int)a.PublishedAt.Offset.TotalMinutes,
        FetchedAtTicks = a.FetchedAt.UtcTicks,
    };

    private static Article FromRow(ArticleRow r)
    {
        var offset = TimeSpan.FromMinutes(r.PublishedOffsetMinutes);
        return new Article
        {
            Id = r.Id, SourceId = r.SourceId, Url = r.Url, Title = r.Title, Lead = r.Lead, Body = r.Body, ImageUrl = r.ImageUrl,
            PublishedAt = new DateTimeOffset(r.PublishedAtTicks, TimeSpan.Zero).ToOffset(offset),
            FetchedAt = new DateTimeOffset(r.FetchedAtTicks, TimeSpan.Zero).ToOffset(offset),
        };
    }
}

public sealed class SqliteAnnotationStore(IDbContextFactory<KhronikaDbContext> factory) : IAnnotationStore
{
    public async Task SaveAsync(AnnotationPair pair, CancellationToken ct)
    {
        var (a, b) = Order(pair.ArticleAId, pair.ArticleBId);
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await db.Annotations.FindAsync([a, b], ct);
        if (row is null) db.Annotations.Add(row = new AnnotationRow { ArticleAId = a, ArticleBId = b });
        row.Label = (int)pair.Label;
        row.AnnotatedAt = pair.AnnotatedAt;
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(string articleAId, string articleBId, CancellationToken ct)
    {
        var (a, b) = Order(articleAId, articleBId);
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Annotations.Where(x => x.ArticleAId == a && x.ArticleBId == b).ExecuteDeleteAsync(ct);
    }

    public async Task<IReadOnlyList<AnnotationPair>> GetAllAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await db.Annotations.AsNoTracking().ToListAsync(ct))
            .Select(r => new AnnotationPair(r.ArticleAId, r.ArticleBId, (PairLabel)r.Label, r.AnnotatedAt))
            .OrderBy(p => p.AnnotatedAt)
            .ToList();
    }

    /// <summary>Пара невпорядкована: (A,B) ≡ (B,A).</summary>
    private static (string, string) Order(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);
}

public sealed class SqliteExperimentStore(IDbContextFactory<KhronikaDbContext> factory) : IExperimentStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public async Task SaveAsync(ExperimentResult result, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        db.Experiments.Add(new ExperimentRow
        {
            Id = result.Id, PipelineId = result.PipelineId, Dataset = result.Dataset,
            RanAtTicks = result.RanAt.UtcTicks, Json = JsonSerializer.Serialize(result, Json),
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ExperimentResult>> GetAllAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await db.Experiments.AsNoTracking().OrderByDescending(e => e.RanAtTicks).ToListAsync(ct))
            .Select(e => JsonSerializer.Deserialize<ExperimentResult>(e.Json, Json)!)
            .ToList();
    }
}

/// <summary>Кеш ембедінгів: пам'ять + запис у SQLite (щоб не рахувати e5 повторно після перезапуску).</summary>
public sealed class SqliteEmbeddingCache(IDbContextFactory<KhronikaDbContext> factory) : IEmbeddingCache
{
    private readonly ConcurrentDictionary<(string, string), float[]> _memory = new();
    private readonly ConcurrentDictionary<string, bool> _loaded = new();

    public bool TryGet(string embedderId, string articleId, out float[] vector)
    {
        if (_loaded.TryAdd(embedderId, true)) Load(embedderId);
        return _memory.TryGetValue((embedderId, articleId), out vector!);
    }

    public void Set(string embedderId, string articleId, float[] vector)
    {
        if (!_memory.TryAdd((embedderId, articleId), vector)) return;
        using var db = factory.CreateDbContext();
        db.Embeddings.Add(new EmbeddingRow { EmbedderId = embedderId, ArticleId = articleId, Vector = MemoryMarshal.AsBytes(vector.AsSpan()).ToArray() });
        db.SaveChanges();
    }

    private void Load(string embedderId)
    {
        using var db = factory.CreateDbContext();
        foreach (var row in db.Embeddings.AsNoTracking().Where(e => e.EmbedderId == embedderId))
            _memory[(embedderId, row.ArticleId)] = MemoryMarshal.Cast<byte, float>(row.Vector).ToArray();
    }
}
