using Khronika.Domain.Text;

namespace Khronika.Domain.Tests;

public class TrendDetectorTests
{
    private static double[] Series(int hours, Func<int, double> f) => Enumerable.Range(0, hours).Select(f).ToArray();

    [Fact]
    public void Young_active_topic_is_new()
    {
        var s = Series(168, h => h >= 160 ? 2 : 0);
        TrendDetector.Detect(s, topicAgeHours: 8).Status.ShouldBe(TrendStatus.New);
    }

    [Fact]
    public void Sharp_growth_in_last_six_hours_is_rising()
    {
        var s = Series(168, h => h >= 162 ? 5 : h % 12 == 0 ? 1 : 0);
        var t = TrendDetector.Detect(s, topicAgeHours: 160);
        t.Status.ShouldBe(TrendStatus.Rising);
        t.Velocity.ShouldBeGreaterThanOrEqualTo(TrendDetector.RisingVelocity);
    }

    [Fact]
    public void Growth_after_two_quiet_days_is_revived()
    {
        var s = Series(168, h => h < 30 ? 2 : h >= 162 ? 5 : 0);
        TrendDetector.Detect(s, topicAgeHours: 160).Status.ShouldBe(TrendStatus.Revived);
    }

    [Fact]
    public void Activity_that_stopped_is_fading()
    {
        var s = Series(168, h => h is >= 120 and < 150 ? 3 : 0);
        TrendDetector.Detect(s, topicAgeHours: 48).Status.ShouldBe(TrendStatus.Fading);
    }

    [Fact]
    public void Even_activity_is_stable()
    {
        var s = Series(168, h => h % 3 == 0 ? 1 : 0);
        TrendDetector.Detect(s, topicAgeHours: 168).Status.ShouldBe(TrendStatus.Stable);
    }

    [Fact]
    public void Detection_is_pure_and_deterministic()
    {
        var s = Series(168, h => (h * 7) % 5);
        TrendDetector.Detect(s, 100).ShouldBe(TrendDetector.Detect(s, 100));
    }
}

public class TextNormalizerTests
{
    [Fact]
    public void Normalizes_case_apostrophes_and_punctuation()
    {
        TextNormalizer.Normalize("П’ятеро, ПОРАНЕНИХ!").Trim().ShouldBe("п'ятеро  поранених");
    }

    [Fact]
    public void Terms_drop_stop_words_and_stem()
    {
        var terms = TextNormalizer.Terms("Росіяни вдарили по Харкову, повідомили у ОВА");
        terms.ShouldNotContain("по");
        terms.ShouldNotContain("повідомили");
        terms.ShouldContain("харков");
    }

    [Fact]
    public void Inflected_forms_share_a_stem()
    {
        TextNormalizer.Stem("відключення").ShouldBe(TextNormalizer.Stem("відключень"));
    }

    [Fact]
    public void Extracts_numbers_with_decimal_comma()
    {
        TextNormalizer.Numbers("Курс 41,85 грн, поранено 5 людей.").ShouldBe(new HashSet<string> { "41.85", "5" }, ignoreOrder: true);
    }
}

public class VectorMathTests
{
    [Fact]
    public void Cosine_of_identical_vectors_is_one()
    {
        VectorMath.Cosine([1, 2, 3], [1, 2, 3]).ShouldBe(1f, 1e-6f);
    }

    [Fact]
    public void Cosine_of_zero_vector_is_zero()
    {
        VectorMath.Cosine([0, 0], [1, 1]).ShouldBe(0f);
    }

    [Fact]
    public void Centroid_is_unit_length()   // інваріант 5
    {
        var c = VectorMath.Centroid([[3, 0, 0, 0, 0, 0, 0, 0, 0], [0, 4, 0, 0, 0, 0, 0, 0, 0]]);
        VectorMath.Norm(c).ShouldBe(1f, 1e-5f);
    }

    [Fact]
    public void Dot_uses_all_elements_beyond_simd_width()
    {
        var a = Enumerable.Range(1, 37).Select(i => (float)i).ToArray();
        VectorMath.Dot(a, a).ShouldBe(a.Sum(x => x * x), 1e-2f);
    }
}

public class PublicationTests
{
    private static Article A(string id, int minute) => new()
    {
        Id = id, SourceId = "s", Url = $"https://x.example/{id}", Title = id,
        PublishedAt = new DateTimeOffset(2026, 10, 23, 12, minute, 0, TimeSpan.Zero),
    };

    [Fact]
    public void Origin_is_the_earliest_article()   // інваріант 2
    {
        var p = Publication.StartWith(A("late", 30));
        p.Add(A("early", 5));
        p.Add(A("middle", 15));
        p.Origin.Id.ShouldBe("early");
        p.Weight.ShouldBe(3);
    }

    [Fact]
    public void Adding_same_article_twice_is_noop()
    {
        var a = A("x", 1);
        var p = Publication.StartWith(a);
        p.Add(a);
        p.Weight.ShouldBe(1);
    }
}
