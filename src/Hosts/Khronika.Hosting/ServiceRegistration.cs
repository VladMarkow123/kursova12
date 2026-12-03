using Khronika.Adapters.Clustering;
using Khronika.Adapters.Dedup;
using Khronika.Adapters.Feeds;
using Khronika.Adapters.Feeds.Fixtures;
using Khronika.Adapters.Messaging;
using Khronika.Adapters.Ml.Classic;
using Khronika.Adapters.Ml.Onnx;
using Khronika.Adapters.Nlp;
using Khronika.Adapters.Persistence.Sqlite;
using Khronika.Application;
using Khronika.Application.Annotation;
using Khronika.Application.Evaluation;
using Khronika.Application.Ingestion;
using Khronika.Application.Pipelines;
using Khronika.Application.Ports;
using Khronika.Application.Queries;
using Khronika.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Khronika.Hosting;

public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.Now;
}

/// <summary>Годинник фікстур: «зараз» зафіксовано на кінці синтетичного тижня.</summary>
public sealed class FixedClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset Now => now;
}

/// <summary>Композиційний корінь профілю lite (спільний для Web і Lab.Cli).</summary>
public static class ServiceRegistration
{
    public static IServiceCollection AddKhronika(this IServiceCollection services, IConfiguration configuration)
    {
        var options = new KhronikaOptions();
        configuration.GetSection(KhronikaOptions.Section).Bind(options);
        if (configuration.GetSection($"{KhronikaOptions.Section}:Pipelines:Definitions").Exists() is false)
            options.Pipelines.Definitions = PipelineOptions.Default().Definitions;

        var paths = new DataPaths(options.ResolveDataDirectory());
        services.AddSingleton(options);
        services.AddSingleton(paths);
        services.AddSingleton(options.Pipelines);
        services.AddSingleton(new PipelineSettings());

        // Час
        services.AddSingleton<IClock>(options.DataSource == DataSourceMode.Fixtures
            ? new FixedClock(FixtureGenerator.DefaultNow)
            : new SystemClock());

        // Сховища, шина
        services.AddSqlitePersistence(paths.Database(options.DataSource));
        services.AddSingleton<InMemoryBus>();
        services.AddSingleton<IMessageBus>(sp => sp.GetRequiredService<InMemoryBus>());

        // Джерела
        services.AddHttpClient("feeds", c =>
        {
            c.Timeout = TimeSpan.FromSeconds(20);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Khronika/2.0 (+coursework news research)");
        });
        services.AddSingleton<IFeedReader, RssFeedReader>();
        services.AddHttpClient("archive", c =>
        {
            c.Timeout = TimeSpan.FromSeconds(40);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Khronika/2.0 (+coursework news research; backfill)");
        });
        services.AddSingleton<IFeedArchive, WaybackFeedArchive>();
        services.AddSingleton<BackfillService>();
        services.AddSingleton<IContentExtractor, SmartReaderExtractor>();
        services.AddSingleton(sp => new ArticleProcessor(
            sp.GetRequiredService<IArticleStore>(), sp.GetRequiredService<IContentExtractor>(), options.ExtractFullText, options.FetchMissingImages));
        services.AddSingleton<IngestionService>();

        // Крок 0 і збагачення
        services.AddSingleton<IDuplicateDetector, MinHashDuplicateDetector>();
        services.AddSingleton<IEntityExtractor, HeuristicEntityExtractor>();
        services.AddSingleton<ISentimentModel, LexiconSentimentModel>();
        services.AddSingleton<ITopicLabeler, CTfIdfTopicLabeler>();
        services.AddSingleton<CorpusBuilder>();

        // A — представлення
        services.AddSingleton<ITextEmbedder, TfIdfEmbedder>();
        services.AddSingleton<ITextEmbedder>(new E5OnnxEmbedder("e5-small-int8", "A2 · e5-small", paths.E5Base));
        services.AddSingleton<ITextEmbedder>(new E5OnnxEmbedder("e5-uk-news-ft-v1", "A3 · e5 дообучений", paths.E5FineTuned));

        // B — рішення про подію
        services.AddSingleton<IThresholdStore>(new JsonThresholdStore(paths.Thresholds));
        services.AddSingleton<IActivePipelineStore>(new JsonActivePipelineStore(paths.ActivePipeline));
        services.AddSingleton(new MatcherModelPaths(paths.Models));
        services.AddSingleton<LightGbmPairMatcher>();
        services.AddSingleton<IEventMatcher, CosineThresholdMatcher>();
        services.AddSingleton<IEventMatcher, CosineTimeDecayMatcher>();
        services.AddSingleton<IEventMatcher>(sp => sp.GetRequiredService<LightGbmPairMatcher>());
        services.AddSingleton<IMatcherTrainer, LightGbmMatcherTrainer>();

        // C — теми
        services.AddSingleton<ITopicClusterer, GreedyCentroidClusterer>();
        services.AddSingleton<ITopicClusterer, UmapHdbscanClusterer>();
        services.AddSingleton<ITopicClusterer, KnnLeidenClusterer>();

        // Use cases
        services.AddSingleton<ComponentRegistry>();
        services.AddSingleton<PipelineRunner>();
        services.AddSingleton<ExperimentRunner>();
        services.AddSingleton<AnalysisCoordinator>();
        services.AddSingleton<NewsQueries>();
        services.AddSingleton<AnnotationService>();
        services.AddSingleton<LabService>();
        services.AddSingleton<RefreshService>();
        services.AddSingleton<ManualRefresh>();
        services.AddSingleton<DataSeeder>();
        return services;
    }
}

/// <summary>Початкові дані: джерела + (у режимі fixtures) синтетичні статті.</summary>
public sealed class DataSeeder(KhronikaOptions options, IArticleStore store, SqliteArticleStore sqlite)
{
    public async Task SeedAsync(CancellationToken ct)
    {
        if (options.DataSource == DataSourceMode.Fixtures)
        {
            var data = FixtureGenerator.Generate(options.FixtureSeed);
            foreach (var s in data.Sources) await store.UpsertSourceAsync(s, ct);
            await sqlite.AddRangeAsync(data.Articles, ct);
            foreach (var s in data.Sources)
                await store.RecordFetchAsync(s.Id, data.Now, s.Id != "pivden", s.Id == "pivden" ? "HTTP 503: стрічка тимчасово недоступна" : null, 0, ct);
        }
        else
        {
            var existing = (await store.GetSourcesAsync(ct)).Select(s => s.Id).ToHashSet();
            foreach (var s in SourceCatalog.Ukrainian.Where(s => !existing.Contains(s.Id))) await store.UpsertSourceAsync(s, ct);
        }
    }
}

public static class SourceExtensions
{
    public static Source WithEnabled(this Source s, bool enabled) => s with { IsEnabled = enabled };
}
