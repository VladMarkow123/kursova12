using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CodeHollow.FeedReader;
using Khronika.Application.Ports;
using Khronika.Domain;

namespace Khronika.Adapters.Feeds;

/// <summary>Реальні українські RSS-стрічки (перевірені в «Хроніці» 2025).</summary>
public static class SourceCatalog
{
    public static IReadOnlyList<Source> Ukrainian { get; } =
    [
        new("pravda", "Українська правда", "https://www.pravda.com.ua/rss/", "https://www.pravda.com.ua"),
        new("bbc-ua", "BBC Україна", "https://feeds.bbci.co.uk/ukrainian/rss.xml", "https://www.bbc.com/ukrainian"),
        new("zn", "Дзеркало тижня", "https://zn.ua/ukr/rss/full.rss", "https://zn.ua"),
        new("lb", "LB.ua", "https://lb.ua/rss/ukr/news.xml", "https://lb.ua"),
        new("glavcom", "Главком", "https://glavcom.ua/xml/rss.xml", "https://glavcom.ua"),
        new("novynarnia", "Новинарня", "https://novynarnia.com/feed/", "https://novynarnia.com"),
        new("censor", "Цензор.НЕТ", "https://censor.net/includes/news_uk.xml", "https://censor.net"),
        new("liga", "ЛІГА.net", "https://www.liga.net/news/all/rss.xml", "https://www.liga.net"),
        new("interfax", "Інтерфакс-Україна", "https://ua.interfax.com.ua/news/last.rss", "https://ua.interfax.com.ua"),
        new("ukrinform", "Укрінформ", "https://www.ukrinform.ua/rss/block-lastnews", "https://www.ukrinform.ua"),
        new("epravda", "Економічна правда", "https://www.epravda.com.ua/rss/", "https://www.epravda.com.ua"),
        new("unian", "УНІАН", "https://rss.unian.net/site/news_ukr.rss", "https://www.unian.ua"),
    ];
}

/// <summary>Читання RSS/Atom (CodeHollow.FeedReader), очищення HTML.</summary>
public sealed partial class RssFeedReader(IHttpClientFactory httpFactory, IClock clock) : IFeedReader
{
    public async Task<IReadOnlyList<Article>> ReadAsync(Source source, CancellationToken ct)
    {
        var http = httpFactory.CreateClient("feeds");
        var xml = await http.GetStringAsync(source.FeedUrl, ct);
        return Parse(xml, source, clock.Now);
    }

    /// <summary>Розбір XML стрічки (спільний для живого RSS і архівних знімків).</summary>
    public static IReadOnlyList<Article> Parse(string xml, Source source, DateTimeOffset now)
    {
        var feed = FeedReader.ReadFromString(xml);
        return feed.Items
            .Where(i => !string.IsNullOrWhiteSpace(i.Link) && !string.IsNullOrWhiteSpace(i.Title))
            .Select(i => new Article
            {
                Id = StableId(i.Link),
                SourceId = source.Id,
                Url = i.Link.Trim(),
                Title = Clean(i.Title),
                Lead = Truncate(Clean(i.Description ?? i.Content ?? ""), 600),
                PublishedAt = i.PublishingDate is { } d ? new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)) : now,
                FetchedAt = now,
                ImageUrl = ExtractImageUrl(i),
            })
            .ToList();
    }

    private static readonly System.Xml.Linq.XNamespace MediaNs = "http://search.yahoo.com/mrss/";

    /// <summary>
    /// Картинка статті (логіка «Хроніки» 2025): enclosure → media:thumbnail → media:content → &lt;img&gt; у content/description.
    /// </summary>
    internal static string? ExtractImageUrl(FeedItem item)
    {
        if (item.SpecificItem is CodeHollow.FeedReader.Feeds.Rss20FeedItem { Enclosure.Url: { } enc } rss
            && IsHttp(enc) && IsImage(rss.Enclosure.MediaType, enc))
            return enc;

        if (item.SpecificItem?.Element is { } el)
        {
            var thumb = el.Descendants(MediaNs + "thumbnail").Select(e => e.Attribute("url")?.Value).FirstOrDefault(IsHttp);
            if (thumb is not null) return thumb;

            var content = el.Descendants(MediaNs + "content")
                .Where(e => IsHttp(e.Attribute("url")?.Value)
                            && (e.Attribute("medium")?.Value == "image" || IsImage(e.Attribute("type")?.Value, e.Attribute("url")!.Value)))
                .Select(e => e.Attribute("url")!.Value)
                .FirstOrDefault();
            if (content is not null) return content;
        }

        return ImgSrc(item.Content) ?? ImgSrc(item.Description);
    }

    internal static string? ImgSrc(string? html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        var m = ImgRegex().Match(html);
        return m.Success && IsHttp(m.Groups["u"].Value) ? System.Net.WebUtility.HtmlDecode(m.Groups["u"].Value) : null;
    }

    private static bool IsHttp(string? url) =>
        url is not null && url.StartsWith("http", StringComparison.OrdinalIgnoreCase);

    internal static bool IsImage(string? mime, string url)
    {
        if (mime?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true) return true;
        var low = url.ToLowerInvariant();
        return low.Contains(".jpg") || low.Contains(".jpeg") || low.Contains(".png") || low.Contains(".webp") || low.Contains(".gif");
    }

    [GeneratedRegex("""<img[^>]+?\b(?:data-src|src)=["'](?<u>[^"'>\s]+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex ImgRegex();

    public static string StableId(string url) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url.Trim())))[..16];

    internal static string Clean(string html)
    {
        var text = TagRegex().Replace(html, " ");
        text = System.Net.WebUtility.HtmlDecode(text);
        // невидимі символи з RSS (zero-width space, BOM, м'який перенос) ламають назви тем і пошук
        text = text.Replace("\u200B", "").Replace("\u200C", "").Replace("\u200D", "").Replace("\uFEFF", "").Replace("\u00AD", "");
        return SpaceRegex().Replace(text, " ").Trim();
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..s.LastIndexOf(' ', max)] + "…";

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRegex();
}

/// <summary>Повний текст статті через SmartReader (порт Mozilla Readability); og:image зі сторінки.</summary>
public sealed partial class SmartReaderExtractor(IHttpClientFactory httpFactory) : IContentExtractor
{
    public async Task<string?> ExtractImageAsync(string url, CancellationToken ct)
    {
        try
        {
            var http = httpFactory.CreateClient("feeds");
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) return null;
            // Мета-теги — у <head>: досить перших 96 КБ, решту сторінки не завантажуємо.
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[96 * 1024];
            var read = 0;
            int n;
            while (read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read), ct)) > 0) read += n;
            return OgImage(System.Text.Encoding.UTF8.GetString(buffer, 0, read));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    internal static string? OgImage(string html)
    {
        foreach (var rx in new[] { OgRegex(), OgReversedRegex() })
        {
            var m = rx.Match(html);
            if (m.Success && m.Groups["u"].Value.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                return System.Net.WebUtility.HtmlDecode(m.Groups["u"].Value);
        }
        return null;
    }

    [GeneratedRegex("""<meta[^>]+(?:property|name)=["'](?:og:image|twitter:image)(?::src)?["'][^>]*content=["'](?<u>[^"']+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex OgRegex();

    [GeneratedRegex("""<meta[^>]+content=["'](?<u>[^"']+)["'][^>]*(?:property|name)=["'](?:og:image|twitter:image)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex OgReversedRegex();

    public async Task<string?> ExtractAsync(string url, CancellationToken ct)
    {
        try
        {
            var http = httpFactory.CreateClient("feeds");
            var html = await http.GetStringAsync(url, ct);
            var article = new SmartReader.Reader(url, html).GetArticle();
            return article.IsReadable ? article.TextContent?.Trim() : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }
}
