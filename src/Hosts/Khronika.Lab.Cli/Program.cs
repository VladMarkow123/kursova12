using System.Globalization;
using System.Text;
using System.Text.Json;
using Khronika.Adapters.Feeds.Fixtures;
using Khronika.Adapters.Persistence.Sqlite;
using Khronika.Application.Evaluation;
using Khronika.Application.Ingestion;
using Khronika.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

var command = args.FirstOrDefault(a => !a.StartsWith('-')) ?? "help";
var builder = Host.CreateApplicationBuilder(args.Where(a => a != command).ToArray());
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddKhronika(builder.Configuration);
using var host = builder.Build();
var sp = host.Services;
var ct = CancellationToken.None;

await sp.InitializeDatabaseAsync(ct);
await sp.GetRequiredService<DataSeeder>().SeedAsync(ct);
var lab = sp.GetRequiredService<LabService>();

switch (command)
{
    case "experiments":
        PrintResults(await lab.RunExperimentsAsync(ct));
        break;

    case "train-matcher":
        foreach (var s in await lab.TrainMatchersAsync(ct))
        {
            Console.WriteLine($"\nB3 for {s.Embedder}: {s.Report.Samples} samples ({s.Report.Positives} positive)");
            Console.WriteLine($"  train AUC {s.Report.TrainAuc:F3} · val AUC {s.Report.ValidationAuc:F3} · val F1 {s.Report.ValidationF1:F3} · threshold {s.Report.BestThreshold:F2}");
            foreach (var (f, w) in s.Report.FeatureImportance.Take(6)) Console.WriteLine($"  {f,-24} {w:P1}");
        }
        break;

    case "tune":
        foreach (var r in await lab.TuneThresholdsAsync(ct))
            Console.WriteLine($"{r.Matcher,-20} {r.Embedder,-18} {r.Parameter} = {r.Best:F3}  (dev {(r.Parameter == "gamma" ? "NMI тем" : "B³-F1")} {r.BestF1:F3})");
        break;

    case "all":
        foreach (var r in await lab.TuneThresholdsAsync(ct)) Console.WriteLine($"tuned {r.Matcher}/{r.Embedder} = {r.Best:F3} (F1 {r.BestF1:F3})");
        foreach (var s in await lab.TrainMatchersAsync(ct)) Console.WriteLine($"trained B3/{s.Embedder}: val AUC {s.Report.ValidationAuc:F3}");
        PrintResults(await lab.RunExperimentsAsync(ct));
        break;

    case "fixtures":
    {
        var dir = Path.Combine(sp.GetRequiredService<DataPaths>().Root, "fixtures");
        Directory.CreateDirectory(dir);
        foreach (var seed in new[] { LabService.TrainSeed, LabService.TestSeed, LabService.DevSeed })
        {
            var data = FixtureGenerator.Generate(seed);
            var gold = data.Gold.ToDictionary(g => g.ArticleId);
            var lines = data.Articles.Select(a => JsonSerializer.Serialize(new
            {
                a.Id, a.SourceId, a.Url, a.Title, a.Lead, a.PublishedAt,
                gold[a.Id].EventKey, gold[a.Id].TopicKey,
            }));
            var file = Path.Combine(dir, $"fixtures-seed{seed}.jsonl");
            await File.WriteAllLinesAsync(file, lines, ct);
            Console.WriteLine($"{file}: {data.Articles.Count} articles, {gold.Values.Select(g => g.EventKey).Distinct().Count()} events");
        }
        break;
    }

    case "fetch":
    {
        var report = await sp.GetRequiredService<IngestionService>().FetchAllAsync(ct);
        var processor = sp.GetRequiredService<ArticleProcessor>();
        var bus = sp.GetRequiredService<Khronika.Adapters.Messaging.InMemoryBus>();
        var added = 0;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await foreach (var m in bus.SubscribeAsync<ArticleFetched>(cts.Token))
                if (await processor.ProcessAsync(m, ct)) added++;
        }
        catch (OperationCanceledException) { }
        Console.WriteLine($"Sources {report.Succeeded}/{report.Sources}, items {report.Articles}, new {added}");
        break;
    }

    case "backfill":
    {
        // Історія за вікно з архівів стрічок (Wayback Machine + посторінковий WordPress RSS), ADR-020.
        var days = double.TryParse(builder.Configuration["days"], System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 7;
        var progress = new Progress<string>(m => Console.Write($"\r{m,-70}"));
        var report = await sp.GetRequiredService<BackfillService>().BackfillAsync(days, progress, ct);
        Console.WriteLine();
        foreach (var r in report.Sources.Where(r => r.Snapshots > 0))
            Console.WriteLine($"{r.SourceName,-22} знімків {r.Snapshots,4} · статей у вікні {r.Seen,5} · нових {r.Added,5}");
        Console.WriteLine($"Разом нових: {report.Added} за {report.Duration.TotalSeconds:F0} с");
        break;
    }

    case "bench":
    {
        // Холодна швидкість представлень (без кешу ембедінгів) — бюджет docs/01 §1.5: ≥ 20 статей/с.
        var texts = FixtureGenerator.Generate(7).Articles.Select(a => a.AnalysisText).Take(256).ToList();
        Console.WriteLine($"CPU: {Environment.ProcessorCount} логічних ядер, тексти: {texts.Count}");
        foreach (var e in sp.GetServices<Khronika.Application.Ports.ITextEmbedder>().Where(e => e.IsAvailable))
        {
            await e.PrepareAsync(texts, ct);
            await e.EmbedAsync(texts.Take(8).ToList(), ct);              // прогрів (завантаження моделі)
            GC.Collect();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < texts.Count; i += 32) await e.EmbedAsync(texts.Skip(i).Take(32).ToList(), ct);
            sw.Stop();
            var ws = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / 1_048_576;
            Console.WriteLine($"{e.Id,-20} {texts.Count / sw.Elapsed.TotalSeconds,8:F1} статей/с   робочий набір процесу {ws} МБ");
        }
        break;
    }

    case "scale":
    {
        // Навантаження «тиждень новин»: кілька синтетичних наборів, зсунутих у часі, разом ≈ --articles статей.
        var target = int.TryParse(builder.Configuration["articles"], out var n) ? n : 5000;
        var runner = sp.GetRequiredService<Khronika.Application.Pipelines.PipelineRunner>();
        var corpusBuilder = sp.GetRequiredService<Khronika.Application.Pipelines.CorpusBuilder>();
        var registry = sp.GetRequiredService<Khronika.Application.Pipelines.ComponentRegistry>();
        var all = new List<Khronika.Domain.Article>();
        var sources = FixtureGenerator.Generate(100).Sources;
        // Шаблони фікстур повторюються між seed, і MinHash коректно склеїв би їх як передруки.
        // Випадковий «хвіст» зі словника корпусу робить тексти унікальними, зберігаючи тематику.
        var vocab = FixtureCatalog.Events.SelectMany(e => e.Leads).SelectMany(l => l.Split(' ')).Where(w => w.Length > 3).Distinct().ToArray();
        var rnd = new Random(1);
        for (var seed = 100; all.Count < target; seed++)
            all.AddRange(FixtureGenerator.Generate(seed, timeShiftHours: (seed - 100) % 6 * 4).Articles.Select(a => new Khronika.Domain.Article
            {
                Id = a.Id, SourceId = a.SourceId, Url = a.Url, Title = a.Title, PublishedAt = a.PublishedAt, FetchedAt = a.FetchedAt,
                Lead = a.Lead + " " + string.Join(' ', Enumerable.Range(0, 14).Select(_ => vocab[rnd.Next(vocab.Length)])),
            }));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var corpus = corpusBuilder.Build(sources, all.Take(target), FixtureGenerator.DefaultNow);
        Console.WriteLine($"Корпус: {corpus.Articles.Count} статей, {corpus.Publications.Count} публікацій, побудова {sw.ElapsedMilliseconds} мс");
        foreach (var def in sp.GetRequiredService<Khronika.Application.PipelineOptions>().Definitions.Where(registry.IsAvailable))
        {
            var r = await runner.RunAsync(def, corpus, null, ct);
            var ws = System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1_048_576;
            Console.WriteLine($"{def.Name,-30} ембед {r.Timings.EmbedMs,6} · події {r.Timings.AssignMs,6} · теми {r.Timings.ClusterMs,6} · назви/тренди {r.Timings.EnrichMs,5} · усього {r.Timings.TotalMs,6} мс · пік {ws} МБ");
        }
        break;
    }

    case "inspect-real":
    {
        // Склад тем на реальних даних (без істини) — для очного аналізу помилок.
        var pipelineId = builder.Configuration["pipeline"] ?? "e5";
        var coordinator = sp.GetRequiredService<Khronika.Application.AnalysisCoordinator>();
        var snap = await coordinator.RebuildAsync(ct);
        if (!snap.Results.TryGetValue(pipelineId, out var res)) { Console.WriteLine($"Конвеєр {pipelineId} недоступний"); break; }
        var take = int.TryParse(builder.Configuration["top"], out var tp) ? tp : 12;
        foreach (var t in res.Topics.Where(t => !t.IsNoise).Take(take))
        {
            Console.WriteLine($"\n■ {t.Title}  [{t.ArticleCount} публ., {t.Events.Count} подій]");
            foreach (var e in t.Events.Take(10)) Console.WriteLine($"    {e.Origin.Title[..Math.Min(95, e.Origin.Title.Length)]}  ({e.SourceCount} дж.)");
        }
        Console.WriteLine($"\nТем: {res.Topics.Count(t => !t.IsNoise)}, шум: {res.Topics.Count(t => t.IsNoise)}, подій: {res.Events.Count}");
        break;
    }

    case "inspect":
    {
        // Аналіз помилок: склад кожної знайденої теми проти істини (fixtures seed 2).
        var pipelineId = builder.Configuration["pipeline"] ?? "classic";
        var def = sp.GetRequiredService<Khronika.Application.PipelineOptions>().Definitions.First(d => d.Id == pipelineId);
        var data = FixtureGenerator.Generate(LabService.TestSeed);
        var corpus = sp.GetRequiredService<Khronika.Application.Pipelines.CorpusBuilder>().Build(data.Sources, data.Articles, data.Now);
        var output = await sp.GetRequiredService<Khronika.Application.Pipelines.PipelineRunner>().RunAsync(def, corpus, null, ct);
        var gold = data.Gold.ToDictionary(g => g.ArticleId);
        foreach (var t in output.Topics.Where(t => !t.IsNoise))
        {
            Console.WriteLine($"\n■ {t.Title}  [{t.ArticleCount}]");
            foreach (var e in t.Events)
                Console.WriteLine($"    {gold[e.Origin.Id].TopicKey,-22} {gold[e.Origin.Id].EventKey,-28} {e.ArticleCount,3}");
        }
        Console.WriteLine($"\nШум: {string.Join(", ", output.Topics.Where(t => t.IsNoise).Select(t => gold[t.Events[0].Origin.Id].EventKey))}");
        break;
    }

    case "export":
    {
        // Корпус для ml/mine_pairs.py (JSONL): усі статті з БД поточного режиму.
        var store = sp.GetRequiredService<Khronika.Application.Ports.IArticleStore>();
        var all = await store.GetPublishedBetweenAsync(DateTimeOffset.MinValue.AddYears(1), DateTimeOffset.MaxValue.AddYears(-1), ct);
        var dir = Path.Combine(sp.GetRequiredService<DataPaths>().Root, "corpus");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "corpus.jsonl");
        await File.WriteAllLinesAsync(file, all.Select(a => JsonSerializer.Serialize(new
        {
            id = a.Id, sourceId = a.SourceId, url = a.Url, title = a.Title, lead = a.Lead, publishedAt = a.PublishedAt,
        })), ct);
        Console.WriteLine($"{file}: {all.Count} articles");
        break;
    }

    case "report":
        PrintResults((await lab.HistoryAsync(ct)).GroupBy(r => r.PipelineId).Select(g => g.First()).ToList());
        break;

    default:
        Console.WriteLine("""
            Khronika Lab CLI
              experiments    прогін усіх доступних конвеєрів на тестовому наборі (fixtures seed 2)
              tune           підбір порогів B1/B2 на dev-наборі (seed 3)
              train-matcher  навчання B3 (LightGBM) на train-наборі (seed 1)
              all            tune → train-matcher → experiments
              fixtures       експорт наборів із істиною в data/fixtures/*.jsonl
              fetch          один цикл збору RSS (з --Khronika:DataSource=Rss)
              export         корпус статей у data/corpus/corpus.jsonl (для ml/mine_pairs.py)
              backfill       історія за 7 днів з архівів стрічок (--days 7, з --Khronika:DataSource=Rss)
              inspect        склад тем проти істини (--pipeline classic)
              report         останні результати з БД
            """);
        break;
}

static void PrintResults(IReadOnlyList<ExperimentResult> results)
{
    Console.WriteLine();
    Console.WriteLine($"{"Конвеєр",-30} {"Подій B³-F1",-20} {"P",6} {"R",6} {"ARI",6} {"Тем NMI",-20} {"Тем/істина",-11} {"ст/с",7} {"мс",6}");
    foreach (var r in results.OrderByDescending(r => r.EventBCubedF1.Value))
        Console.WriteLine($"{r.PipelineName,-30} {r.EventBCubedF1.Value,5:F3} [{r.EventBCubedF1.Low:F2}–{r.EventBCubedF1.High:F2}]  " +
                          $"{r.EventBCubedPrecision,6:F3} {r.EventBCubedRecall,6:F3} {r.EventAri,6:F3} " +
                          $"{r.TopicNmi.Value,5:F3} [{r.TopicNmi.Low:F2}–{r.TopicNmi.High:F2}]  {r.PredictedTopics,4}/{r.GoldTopics,-6} " +
                          $"{r.ArticlesPerSecond,7:F0} {r.TotalMs,6}");
}
