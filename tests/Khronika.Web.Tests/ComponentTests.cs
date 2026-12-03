using Bunit;
using Khronika.Application.Queries;
using Khronika.Domain;
using Khronika.Web.Ui;

namespace Khronika.Web.Tests;

public class ComponentTests : TestContext
{
    [Theory]
    [InlineData(TrendStatus.Rising, "Росте")]
    [InlineData(TrendStatus.New, "Нова")]
    [InlineData(TrendStatus.Fading, "Згасає")]
    [InlineData(TrendStatus.Revived, "Повернулась")]
    public void Trend_badge_always_has_text_and_icon(TrendStatus status, string label)   // не лише колір
    {
        var cut = RenderComponent<TrendBadge>(p => p.Add(x => x.Trend, new TrendState(status, 2.5, 3, 10, 20)));
        cut.Markup.ShouldContain(label);
        cut.FindAll("svg").Count.ShouldBe(1);
        cut.Find(".trend").ClassList.ShouldContain($"trend--{status.ToString().ToLowerInvariant()}");
    }

    [Fact]
    public void Sentiment_scale_has_accessible_label_and_sign()
    {
        var cut = RenderComponent<SentimentScale>(p => p.Add(x => x.Value, -0.4));
        cut.Find("[role=img]").GetAttribute("aria-label")!.ShouldContain("негативна");
        cut.Markup.ShouldContain("-0,40");
        cut.Find(".sent").ClassList.ShouldContain("sent--neg");
    }

    [Fact]
    public void Treemap_renders_a_link_per_topic_and_nested_subtopics()
    {
        TopicTile[] tiles =
        [
            new("t1", "Війна", 60, TrendStatus.Rising,
                [new("s1", "Обстріли Харкова", 35, TrendStatus.Peak, []), new("s2", "Переговори", 25, TrendStatus.Stable, [])]),
            new("t2", "Енергетика", 30, TrendStatus.New, []),
            new("t3", "Спорт", 10, TrendStatus.Stable, []),
        ];
        var cut = RenderComponent<Treemap>(p => p.Add(x => x.Tiles, tiles).Add(x => x.Query, "?period=3d"));
        var hrefs = cut.FindAll("a").Select(a => a.GetAttribute("href")).ToList();
        hrefs.ShouldContain("topics/t1?period=3d");
        hrefs.ShouldContain("topics/s1?period=3d");
        hrefs.ShouldContain("topics/t3?period=3d");
        cut.FindAll("a").ShouldAllBe(a => !string.IsNullOrEmpty(a.GetAttribute("aria-label")));
    }

    [Fact]
    public void Large_tiles_show_photo_small_tiles_stay_plain()
    {
        TopicTile[] tiles =
        [
            new("big", "Велика тема", 80, TrendStatus.Rising, [], "https://cdn.example/big.jpg"),
            new("tiny", "Крихітна", 1, TrendStatus.Stable, [], "https://cdn.example/tiny.jpg"),
        ];
        var cut = RenderComponent<Treemap>(p => p.Add(x => x.Tiles, tiles));
        var images = cut.FindAll("image").Select(i => i.GetAttribute("href")).ToList();
        images.ShouldBe(["https://cdn.example/big.jpg"]);
        cut.Markup.ShouldContain("on-photo");
    }

    [Fact]
    public void Topic_bars_list_is_ordered_and_linked()
    {
        TopicTile[] tiles = [new("a", "Перша", 10, TrendStatus.Stable, []), new("b", "Друга", 5, TrendStatus.Fading, [])];
        var cut = RenderComponent<TopicBars>(p => p.Add(x => x.Tiles, tiles));
        cut.FindAll("li").Count.ShouldBe(2);
        cut.Find("a").GetAttribute("href").ShouldBe("topics/a");
    }

    [Fact]
    public void Area_chart_summarizes_peak_for_screen_readers()
    {
        var values = Enumerable.Range(0, 48).Select(i => i == 30 ? 7.0 : 1.0).ToList();
        var start = new DateTimeOffset(2026, 10, 21, 18, 0, 0, TimeSpan.FromHours(3));
        var cut = RenderComponent<AreaChart>(p => p.Add(x => x.Values, values).Add(x => x.Start, start));
        cut.Find("svg").GetAttribute("aria-label")!.ShouldContain("пік");
        cut.Find("figcaption").TextContent.ShouldContain("7 за годину");
    }

    [Fact]
    public void Empty_state_has_status_role()
    {
        var cut = RenderComponent<EmptyState>(p => p.Add(x => x.Title, "Порожньо").Add(x => x.Text, "Пояснення"));
        cut.Find("[role=status] h2").TextContent.ShouldBe("Порожньо");
    }
}

public class FormattingTests
{
    [Theory]
    [InlineData(1, "публікація")]
    [InlineData(3, "публікації")]
    [InlineData(5, "публікацій")]
    [InlineData(11, "публікацій")]
    [InlineData(21, "публікація")]
    [InlineData(112, "публікацій")]
    public void Ukrainian_plurals(int n, string word) => Fmt.Publications(n).ShouldEndWith(word);

    [Theory]
    [InlineData(1.5, "+50%")]
    [InlineData(13.3, "×13")]
    [InlineData(0.25, "−75%")]
    public void Velocity_is_human_readable(double v, string expected) => Fmt.Velocity(v).ShouldBe(expected);

    [Fact]
    public void Relative_time()
    {
        var now = new DateTimeOffset(2026, 10, 23, 18, 0, 0, TimeSpan.Zero);
        Fmt.Ago(now.AddMinutes(-12), now).ShouldBe("12 хв тому");
        Fmt.Ago(now.AddHours(-49), now).ShouldBe("2 дні тому");
    }
}

public class TreemapLayoutTests
{
    [Fact]
    public void Areas_are_proportional_and_fill_the_bounds()
    {
        double[] values = [50, 25, 15, 10];
        var bounds = new Rect(0, 0, 1000, 500);
        var rects = TreemapLayout.Squarify(values, bounds);
        rects.Sum(r => r.Area).ShouldBe(bounds.Area, 1e-6);
        for (var i = 0; i < values.Length; i++) rects[i].Area.ShouldBe(bounds.Area * values[i] / 100, 1e-6);
    }

    [Fact]
    public void Rectangles_stay_inside_bounds_and_do_not_overlap()
    {
        var rects = TreemapLayout.Squarify([9, 7, 6, 4, 3, 2, 2, 1], new Rect(0, 0, 800, 400));
        rects.ShouldAllBe(r => r.X >= -1e-9 && r.Y >= -1e-9 && r.X + r.W <= 800 + 1e-6 && r.Y + r.H <= 400 + 1e-6);
        for (var i = 0; i < rects.Count; i++)
            for (var j = i + 1; j < rects.Count; j++)
            {
                var a = rects[i];
                var b = rects[j];
                var overlap = Math.Max(0, Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X)) *
                              Math.Max(0, Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y));
                overlap.ShouldBeLessThan(1e-6);
            }
    }

    [Fact]
    public void Aspect_ratios_are_reasonable()
    {
        var rects = TreemapLayout.Squarify([30, 25, 20, 15, 10], new Rect(0, 0, 1000, 540));
        rects.ShouldAllBe(r => Math.Max(r.W / r.H, r.H / r.W) < 4);
    }

    [Fact]
    public void Wrap_respects_line_limit()
    {
        var lines = TreemapLayout.Wrap("Укренерго запровадило графіки відключень на 24 жовтня у всіх областях", 160, 14, 2);
        lines.Count.ShouldBeLessThanOrEqualTo(2);
        lines[^1].ShouldEndWith("…");
    }
}
