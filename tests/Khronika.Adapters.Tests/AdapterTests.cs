using Khronika.Adapters.Dedup;
using Khronika.Adapters.Feeds;
using Khronika.Adapters.Feeds.Fixtures;
using Khronika.Adapters.Ml.Classic;
using Khronika.Adapters.Ml.Onnx;
using Khronika.Adapters.Nlp;
using Khronika.Adapters.Persistence.Sqlite;
using Khronika.Application.Ports;
using Khronika.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Khronika.Adapters.Tests;

public class MinHashTests
{
    private static Article A(string id, string title, string lead, int hour = 12) => new()
    {
        Id = id, SourceId = "s", Url = $"https://x.example/{id}", Title = title, Lead = lead,
        PublishedAt = new DateTimeOffset(2026, 10, 23, hour, 0, 0, TimeSpan.Zero),
    };

    private const string Lead = "Увечері російські війська атакували Салтівський район Харкова керованими авіабомбами, поранено п'ятьох людей.";

    [Fact]
    public void Reprint_with_prefix_is_detected()
    {
        var d = new MinHashDuplicateDetector();
        var original = A("o", "Удар по Салтівці: п'ятеро поранених", Lead);
        d.Index(original);
        d.FindDuplicateOf(A("r", "Терміново: Удар по Салтівці: п'ятеро поранених", Lead)).ShouldBe("o");
    }

    [Fact]
    public void Different_story_is_not_a_duplicate()
    {
        var d = new MinHashDuplicateDetector();
        d.Index(A("o", "Удар по Салтівці: п'ятеро поранених", Lead));
        d.FindDuplicateOf(A("x", "НБУ встановив курс 41,85 грн за долар", "Офіційний курс гривні знизився на два копійки.")).ShouldBeNull();
    }

    [Fact]
    public void Same_text_outside_72h_window_is_not_glued()
    {
        var d = new MinHashDuplicateDetector();
        var title = "Удар по Салтівці: п'ятеро поранених";
        var old = A("o", title, Lead);
        d.Index(new Article { Id = "o", SourceId = "s", Url = "u", Title = title, Lead = Lead, PublishedAt = old.PublishedAt.AddDays(-4) });
        d.FindDuplicateOf(A("n", title, Lead)).ShouldBeNull();
    }

    [Fact]
    public void Signature_estimate_is_close_to_exact_jaccard()
    {
        var d = new MinHashDuplicateDetector();
        var t1 = "один два три чотири пять шість сім вісім девять десять одинадцять дванадцять";
        var t2 = "один два три чотири пять шість сім вісім інше слово тут зовсім";
        var s1 = d.Shingles(t1);
        var s2 = d.Shingles(t2);
        var exact = (double)s1.Intersect(s2).Count() / s1.Union(s2).Count();
        MinHashDuplicateDetector.Estimate(d.Signature(t1)!, d.Signature(t2)!).ShouldBe(exact, 0.15);
    }
}

public class TfIdfTests
{
    [Fact]
    public async Task Related_texts_are_closer_than_unrelated()
    {
        var e = new TfIdfEmbedder();
        string[] corpus =
        [
            "Укренерго запровадило графіки відключень світла",
            "Графіки відключень світла діятимуть завтра",
            "Шахтар переміг у Лізі конференцій",
            "НБУ встановив курс гривні",
        ];
        await e.PrepareAsync(corpus, CancellationToken.None);
        var v = await e.EmbedAsync(corpus, CancellationToken.None);
        VectorMath.Cosine(v[0], v[1]).ShouldBeGreaterThan(VectorMath.Cosine(v[0], v[2]));
    }

    [Fact]
    public async Task Terms_from_a_single_article_do_not_dilute_similarity()
    {
        // 60 статей: пари однакових за змістом, кожна з унікальним «шумовим» словом.
        var corpus = Enumerable.Range(0, TfIdfEmbedder.MinCorpusForDfFilter + 10)
            .Select(i => $"Подія{i / 2} сталася шумслово{i}")
            .ToList();
        var e = new TfIdfEmbedder();
        await e.PrepareAsync(corpus, CancellationToken.None);
        var v = await e.EmbedAsync(corpus.Take(2).ToList(), CancellationToken.None);
        // Унікальні слова не в словнику → дві статті про одну подію мають однакові вектори.
        ((double)VectorMath.Cosine(v[0], v[1])).ShouldBe(1.0, 1e-6);
    }

    [Fact]
    public async Task Embedding_without_vocabulary_fails_clearly()
    {
        await Should.ThrowAsync<InvalidOperationException>(() => new TfIdfEmbedder().EmbedAsync(["текст"], CancellationToken.None));
    }
}

public class MatcherContractTests
{
    private static EventMatchFeatures F(double cos, double hours) =>
        new(cos, cos, cos, 0, 0, 0, 0, hours, hours, 1, 1, 0, 0);

    private static readonly string Dir = Path.Combine(Path.GetTempPath(), "khronika-tests-" + Guid.NewGuid().ToString("N"));

    public static IEnumerable<object[]> Matchers()
    {
        var store = new JsonThresholdStore(Path.Combine(Dir, "t.json"));
        yield return [new CosineThresholdMatcher(store)];
        yield return [new CosineTimeDecayMatcher(store)];
    }

    [Theory, MemberData(nameof(Matchers))]
    public void Higher_similarity_never_scores_lower(IEventMatcher m)
    {
        m.Score(F(0.9, 2), "e5-small-int8").ShouldBeGreaterThan(m.Score(F(0.5, 2), "e5-small-int8"));
    }

    [Theory, MemberData(nameof(Matchers))]
    public void Thresholds_differ_between_tfidf_and_e5(IEventMatcher m)
    {
        m.ThresholdFor("tfidf-v1").ShouldBeLessThan(m.ThresholdFor("e5-small-int8"));
    }

    [Fact]
    public void Time_decay_penalizes_older_events()
    {
        var m = new CosineTimeDecayMatcher(new JsonThresholdStore(Path.Combine(Dir, "t2.json")));
        m.Score(F(0.9, 40), "tfidf-v1").ShouldBeLessThan(m.Score(F(0.9, 1), "tfidf-v1"));
    }

    [Fact]
    public void Threshold_store_persists_values()
    {
        var path = Path.Combine(Dir, "persist.json");
        new JsonThresholdStore(path).Set("k", 0.42);
        new JsonThresholdStore(path).Get("k", 0).ShouldBe(0.42);
    }

    [Fact]
    public void LightGbm_matcher_is_unavailable_without_model()
    {
        var m = new LightGbmPairMatcher(new MatcherModelPaths(Dir), new JsonThresholdStore(Path.Combine(Dir, "x.json")));
        m.IsAvailableFor("tfidf-v1").ShouldBeFalse();
    }

    [Fact]
    public void LightGbm_trains_and_separates_obvious_cases()
    {
        var rng = new Random(3);
        var samples = Enumerable.Range(0, 400).Select(i =>
        {
            var same = i % 2 == 0;
            var cos = same ? 0.7 + rng.NextDouble() * 0.3 : rng.NextDouble() * 0.4;
            return (F(cos, rng.NextDouble() * 10), same);
        }).ToList();
        var path = Path.Combine(Dir, "matcher-lightgbm-fake.zip");
        var report = new LightGbmMatcherTrainer().Train(samples, path, seed: 1);
        report.ValidationAuc.ShouldBeGreaterThan(0.95);
        report.FeatureImportance[0].Feature.ShouldStartWith("cos");

        var m = new LightGbmPairMatcher(new MatcherModelPaths(Dir), new JsonThresholdStore(Path.Combine(Dir, "y.json")));
        m.IsAvailableFor("fake").ShouldBeTrue();
        m.Score(F(0.95, 1), "fake").ShouldBeGreaterThan(m.Score(F(0.1, 1), "fake"));
    }
}

public class NlpTests
{
    [Fact]
    public void Extracts_locations_and_organizations_from_gazetteer()
    {
        var e = new HeuristicEntityExtractor().Extract("Укренерго запровадило графіки. У Харкові та Києві діють обмеження, повідомили в НБУ.");
        e.ShouldContain(x => x.Normalized == "Укренерго" && x.Type == EntityType.Organization);
        e.ShouldContain(x => x.Normalized == "Харків" && x.Type == EntityType.Location);
        e.ShouldContain(x => x.Normalized == "Київ" && x.Type == EntityType.Location);
        e.ShouldContain(x => x.Normalized == "НБУ");
    }

    [Fact]
    public void Two_capitalized_words_mid_sentence_are_a_person()
    {
        var e = new HeuristicEntityExtractor().Extract("Тенісистка Олена Коваль вийшла у чвертьфінал.");
        e.ShouldContain(x => x.Type == EntityType.Person && x.Surface == "Олена Коваль");
    }

    [Theory]
    [InlineData("Удар по Харкову: загинули і поранені", -1)]
    [InlineData("Шахтар здобув перемогу і вийшов у фінал", 1)]
    public void Lexicon_sentiment_has_expected_sign(string text, int sign) =>
        Math.Sign(new LexiconSentimentModel().Predict(text)).ShouldBe(sign);

    [Theory]
    [InlineData("Терміново: Графіки відключень повертаються", "Графіки відключень повертаються")]
    [InlineData("Оновлено: У Києві перевищено епідпоріг", "У Києві перевищено епідпоріг")]
    [InlineData("Терміновий ремонт ТЕЦ", "Терміновий ремонт ТЕЦ")]
    public void Service_prefixes_are_removed_from_topic_titles(string input, string expected) =>
        CTfIdfTopicLabeler.StripServicePrefix(input).ShouldBe(expected);

    [Fact]
    public void Long_titles_are_shortened_at_word_boundary()
    {
        var s = CTfIdfTopicLabeler.Shorten(new string('а', 10) + " " + string.Join(" ", Enumerable.Repeat("слово", 20)));
        s.Length.ShouldBeLessThanOrEqualTo(CTfIdfTopicLabeler.MaxTitleLength + 1);
        s.ShouldEndWith("…");
    }
}

public class FixtureTests
{
    [Fact]
    public void Same_seed_gives_identical_dataset()
    {
        var a = FixtureGenerator.Generate(5);
        var b = FixtureGenerator.Generate(5);
        a.Articles.Select(x => (x.Id, x.Title, x.PublishedAt)).ShouldBe(b.Articles.Select(x => (x.Id, x.Title, x.PublishedAt)));
    }

    [Fact]
    public void Every_article_has_gold_and_nothing_is_in_the_future()
    {
        var d = FixtureGenerator.Generate(2);
        d.Gold.Select(g => g.ArticleId).ShouldBe(d.Articles.Select(a => a.Id), ignoreOrder: true);
        d.Articles.ShouldAllBe(a => a.PublishedAt <= d.Now);
        d.Articles.Select(a => a.Url).Distinct().Count().ShouldBe(d.Articles.Count);
    }

    [Fact]
    public void Different_seeds_have_disjoint_ids()   // кеш ембедінгів не повинен змішувати набори
    {
        var a = FixtureGenerator.Generate(1).Articles.Select(x => x.Id).ToHashSet();
        FixtureGenerator.Generate(2).Articles.ShouldAllBe(x => !a.Contains(x.Id));
    }
}

public class SqliteStoreTests
{
    [Fact]
    public async Task Adding_same_url_twice_is_noop_and_reads_back_by_time()   // інваріант 1
    {
        var path = Path.Combine(Path.GetTempPath(), $"khronika-{Guid.NewGuid():N}.db");
        var sp = new ServiceCollection().AddSqlitePersistence(path).BuildServiceProvider();
        await sp.InitializeDatabaseAsync();
        var store = sp.GetRequiredService<IArticleStore>();
        var t = new DateTimeOffset(2026, 10, 23, 12, 0, 0, TimeSpan.FromHours(3));
        var a = new Article { Id = "1", SourceId = "s", Url = "https://x.example/1", Title = "T", PublishedAt = t };

        (await store.AddAsync(a, CancellationToken.None)).ShouldBeTrue();
        (await store.AddAsync(a, CancellationToken.None)).ShouldBeFalse();
        var back = await store.GetPublishedBetweenAsync(t.AddHours(-1), t.AddHours(1), CancellationToken.None);
        back.Count.ShouldBe(1);
        back[0].PublishedAt.ShouldBe(t);
        back[0].PublishedAt.Offset.ShouldBe(TimeSpan.FromHours(3));
    }

    [Fact]
    public async Task Annotation_pairs_are_unordered()
    {
        var path = Path.Combine(Path.GetTempPath(), $"khronika-{Guid.NewGuid():N}.db");
        var sp = new ServiceCollection().AddSqlitePersistence(path).BuildServiceProvider();
        await sp.InitializeDatabaseAsync();
        var store = sp.GetRequiredService<IAnnotationStore>();
        await store.SaveAsync(new AnnotationPair("b", "a", PairLabel.Same, DateTimeOffset.Now), CancellationToken.None);
        await store.SaveAsync(new AnnotationPair("a", "b", PairLabel.Different, DateTimeOffset.Now), CancellationToken.None);
        var all = await store.GetAllAsync(CancellationToken.None);
        all.Count.ShouldBe(1);
        all[0].Label.ShouldBe(PairLabel.Different);
    }

    [Fact]
    public async Task Sliding_window_deletes_old_articles_but_keeps_annotated()
    {
        var path = Path.Combine(Path.GetTempPath(), $"khronika-{Guid.NewGuid():N}.db");
        var sp = new ServiceCollection().AddSqlitePersistence(path).BuildServiceProvider();
        await sp.InitializeDatabaseAsync();
        var store = sp.GetRequiredService<IArticleStore>();
        var cache = sp.GetRequiredService<IEmbeddingCache>();
        var now = new DateTimeOffset(2026, 10, 23, 18, 0, 0, TimeSpan.Zero);
        Article Make(string id, double daysAgo) => new() { Id = id, SourceId = "s", Url = $"https://x.example/{id}", Title = id, PublishedAt = now.AddDays(-daysAgo) };
        foreach (var a in new[] { Make("fresh", 1), Make("old", 9), Make("old-annotated", 10) }) await store.AddAsync(a, CancellationToken.None);
        cache.Set("e5", "old", [1f, 0f]);

        var deleted = await store.DeleteOlderThanAsync(now.AddDays(-7), new HashSet<string> { "old-annotated" }, CancellationToken.None);

        deleted.ShouldBe(1);
        var left = await store.GetPublishedBetweenAsync(now.AddDays(-30), now, CancellationToken.None);
        left.Select(a => a.Id).ShouldBe(["old-annotated", "fresh"], ignoreOrder: true);
        var fresh = new ServiceCollection().AddSqlitePersistence(path).BuildServiceProvider().GetRequiredService<IEmbeddingCache>();
        fresh.TryGet("e5", "old", out _).ShouldBeFalse();
    }

    [Fact]
    public void Rss_cleaning_removes_tags_entities_and_invisible_characters() =>
        RssFeedReader.Clean("\u200B<b>У Львові</b>&nbsp;помер\u00AD артист").ShouldBe("У Львові помер артист");

    [Theory]
    [InlineData("<p><img class=\"x\" src=\"https://cdn.example/a.jpg\" /></p>", "https://cdn.example/a.jpg")]
    [InlineData("<img data-src=\"https://cdn.example/lazy.webp\">", "https://cdn.example/lazy.webp")]
    [InlineData("<img src=\"/relative.png\">", null)]
    [InlineData("без картинки", null)]
    public void Image_is_extracted_from_html(string html, string? expected) => RssFeedReader.ImgSrc(html).ShouldBe(expected);

    [Fact]
    public void Fixture_articles_have_topic_covers()
    {
        var d = FixtureGenerator.Generate(2);
        d.Articles.Count(a => a.ImageUrl is not null).ShouldBeGreaterThan(d.Articles.Count / 2);
        d.Articles.Where(a => a.ImageUrl is not null).ShouldAllBe(a => a.ImageUrl!.StartsWith("fixtures/"));
    }

    [Fact]
    public void Rss_stable_id_depends_only_on_url() =>
        RssFeedReader.StableId(" https://x.example/a ").ShouldBe(RssFeedReader.StableId("https://x.example/a"));
}

public class UnigramTokenizerTests
{
    [Fact]
    public void Viterbi_prefers_higher_probability_segmentation()
    {
        var path = Path.Combine(Path.GetTempPath(), $"tok-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
        {"model":{"type":"Unigram","unk_id":3,"vocab":[
          ["<s>",0],["<pad>",0],["</s>",0],["<unk>",0],
          ["▁",-3],["▁ха",-4],["рків",-4],["▁харків",-2],["х",-6],["а",-6],["р",-6],["к",-6],["і",-6],["в",-6]
        ]}}
        """);
        var tok = UnigramTokenizer.FromTokenizerJson(path);
        tok.Encode("харків").ShouldBe([0, 7, 2]);         // <s> ▁харків </s>
        tok.Encode("харків ?").ShouldBe([0, 7, 4, 3, 2]);  // невідомий символ → <unk>
    }
}
