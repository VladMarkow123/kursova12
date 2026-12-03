using Khronika.Domain;

namespace Khronika.Application.Queries;

public enum Period { Day, ThreeDays, Week }

public static class PeriodExtensions
{
    public static TimeSpan Span(this Period p) => p switch
    {
        Period.Day => TimeSpan.FromHours(24),
        Period.ThreeDays => TimeSpan.FromDays(3),
        _ => TimeSpan.FromDays(7),
    };

    public static string Code(this Period p) => p switch { Period.Day => "24h", Period.ThreeDays => "3d", _ => "7d" };

    public static string Label(this Period p) => p switch { Period.Day => "24 години", Period.ThreeDays => "3 дні", _ => "7 днів" };

    public static Period Parse(string? code) => code switch { "3d" => Period.ThreeDays, "7d" => Period.Week, _ => Period.Day };
}

public sealed record TopicTile(string Id, string Title, int Count, TrendStatus Trend, IReadOnlyList<TopicTile> Children, string? ImageUrl = null);

public sealed record TopicSummary(
    string Id, string Title, IReadOnlyList<string> Keywords, int ArticleCount, int SourceCount,
    TrendState Trend, double Sentiment, DateTimeOffset LastActiveAt, IReadOnlyList<double> Sparkline,
    string? ParentId, string? ParentTitle, int SubtopicCount, string? ImageUrl = null);

public sealed record EventSummary(
    string Id, string Title, DateTimeOffset At, DateTimeOffset LastAt, string? TopicId, string? TopicTitle,
    int SourceCount, int ArticleCount, string OriginSourceName, string? ImageUrl = null);

public sealed record OverviewDto(
    Period Period, DateTimeOffset UpdatedAt, int ArticleCount, int PublicationCount, int SourceCount,
    IReadOnlyList<TopicTile> Treemap, IReadOnlyList<TopicSummary> Rising, int FadingCount,
    IReadOnlyList<EventSummary> LatestEvents, string PipelineName, DateTimeOffset? DataSince = null);

public sealed record ArticleDto(
    string Id, string Title, string Lead, string Url, string SourceId, string SourceName,
    DateTimeOffset PublishedAt, float Sentiment, string? ImageUrl = null);

public sealed record SourceShare(string SourceId, string SourceName, int Articles, int FirstReports, double Sentiment);

public sealed record EntityCount(string Name, EntityType Type, int Count);

public sealed record TopicDetailsDto(
    TopicSummary Summary, IReadOnlyList<double> Hourly, DateTimeOffset HourlyStart,
    IReadOnlyList<TopicSummary> Subtopics, IReadOnlyList<EventSummary> Events,
    IReadOnlyList<SourceShare> Sources, IReadOnlyList<EntityCount> Entities, ArticleDto? Representative);

public sealed record PublicationDto(ArticleDto Origin, IReadOnlyList<ArticleDto> Reprints);

public sealed record PropagationPoint(string SourceName, DateTimeOffset At, double DelayMinutes, bool IsFirst, bool IsReprint);

public sealed record EventDetailsDto(
    string Id, string Title, string Lead, DateTimeOffset FirstAt, DateTimeOffset LastAt,
    string? TopicId, string? TopicTitle, string? ParentTopicId, string? ParentTopicTitle,
    string OriginSourceName, IReadOnlyList<PublicationDto> Publications,
    IReadOnlyList<PropagationPoint> Propagation, IReadOnlyList<EntityCount> Entities, double Sentiment,
    string? ImageUrl = null);

public sealed record SourceStatsDto(
    string Id, string Name, string SiteUrl, bool IsEnabled, int Articles, double FirstShare, double Originality,
    double? MedianDelayMinutes, DateTimeOffset? LastSuccessAt, string? LastError,
    IReadOnlyList<(string TopicId, string Title, int Count)> TopTopics, IReadOnlyList<double> Daily);

public sealed record SearchHit(ArticleDto Article, double Score);

public sealed record SearchGroup(TopicSummary? Topic, IReadOnlyList<SearchHit> Hits);

public sealed record SearchResultDto(string Query, int Total, IReadOnlyList<SearchGroup> Groups);
