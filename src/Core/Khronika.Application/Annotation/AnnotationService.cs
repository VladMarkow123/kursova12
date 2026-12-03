using Khronika.Application.Ports;
using Khronika.Application.Queries;
using Khronika.Domain;
using Khronika.Domain.Text;

namespace Khronika.Application.Annotation;

public sealed record AnnotationTask(ArticleDto A, ArticleDto B, double Similarity, IReadOnlyList<string> SharedTerms, IReadOnlyList<string> SharedNumbers);

public sealed record AnnotationProgress(int Done, int Target, int Same, int Different, int Unsure);

/// <summary>
/// Розмітка пар «одна подія / різні» (docs/05 §5.4.8). Активний відбір: більше пар
/// у зоні невизначеності (середня схожість), щоб розмітка давала максимум інформації.
/// </summary>
public sealed class AnnotationService(AnalysisCoordinator coordinator, IAnnotationStore store, NewsQueries queries)
{
    public const int Target = 1500;
    private (DateTimeOffset BuiltAt, List<(Publication A, Publication B, double S)> Pairs, double Center)? _cache;

    public async Task<AnnotationProgress> ProgressAsync(CancellationToken ct)
    {
        var all = await store.GetAllAsync(ct);
        return new AnnotationProgress(all.Count, Target,
            all.Count(p => p.Label == PairLabel.Same), all.Count(p => p.Label == PairLabel.Different), all.Count(p => p.Label == PairLabel.Unsure));
    }

    public async Task<AnnotationTask?> NextAsync(int skip, CancellationToken ct)
    {
        var snap = await coordinator.EnsureBuiltAsync(ct);
        var result = snap.Active;
        if (result is null) return null;

        var done = (await store.GetAllAsync(ct)).Select(p => Key(p.ArticleAId, p.ArticleBId)).ToHashSet();
        var (sims, center) = Candidates(snap, result);
        if (sims.Count == 0) return null;

        var next = sims
            .Where(x => !done.Contains(Key(x.A.Origin.Id, x.B.Origin.Id)))
            .OrderBy(x => Math.Abs(x.S - center))
            .ThenBy(x => x.A.Origin.Id, StringComparer.Ordinal)
            .Skip(skip)
            .FirstOrDefault();
        if (next.A is null) return null;

        var articles = await queries.GetArticlesAsync([next.A.Origin.Id, next.B.Origin.Id], ct);
        var ta = TextNormalizer.Terms(next.A.Origin.AnalysisText).ToHashSet();
        var tb = TextNormalizer.Terms(next.B.Origin.AnalysisText).ToHashSet();
        var numbers = TextNormalizer.Numbers(next.A.Origin.AnalysisText).Intersect(TextNormalizer.Numbers(next.B.Origin.AnalysisText)).ToList();
        return new AnnotationTask(
            articles.First(a => a.Id == next.A.Origin.Id), articles.First(a => a.Id == next.B.Origin.Id),
            Math.Round(next.S, 3), ta.Intersect(tb).ToList(), numbers);
    }

    /// <summary>Пари-кандидати кешуються до наступної перебудови аналізу (O(n²) у вікні 72 год).</summary>
    private (List<(Publication A, Publication B, double S)>, double) Candidates(AnalysisSnapshot snap, Pipelines.PipelineResult result)
    {
        if (_cache is { } c && c.BuiltAt == snap.BuiltAt) return (c.Pairs, c.Center);
        var pubs = snap.Corpus.Publications.OrderBy(p => p.Origin.PublishedAt).ToList();
        var pairs = new List<(Publication A, Publication B, double S)>();
        for (var i = 0; i < pubs.Count; i++)
        {
            var best = new List<(Publication, Publication, double)>();
            for (var j = i + 1; j < pubs.Count && pubs[j].Origin.PublishedAt - pubs[i].Origin.PublishedAt <= TimeSpan.FromHours(72); j++)
                best.Add((pubs[i], pubs[j], VectorMath.Dot(result.PublicationVectors[pubs[i].Id], result.PublicationVectors[pubs[j].Id])));
            pairs.AddRange(best.OrderByDescending(x => x.Item3).Take(8));   // 8 найближчих сусідів кожної публікації
        }
        var ordered = pairs.Select(x => x.S).Order().ToList();
        // «Зона невизначеності» — верхня частина розподілу схожостей найближчих сусідів (85-й перцентиль):
        // нижче — очевидно різні новини, вище — очевидні передруки; інформативні пари посередині.
        var center = ordered.Count == 0 ? 0 : ordered[(int)(ordered.Count * 0.85)];
        _cache = (snap.BuiltAt, pairs, center);
        return (pairs, center);
    }

    public Task SaveAsync(string a, string b, PairLabel label, DateTimeOffset at, CancellationToken ct) =>
        store.SaveAsync(new AnnotationPair(a, b, label, at), ct);

    public Task UndoAsync(string a, string b, CancellationToken ct) => store.DeleteAsync(a, b, ct);

    private static string Key(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? $"{a}|{b}" : $"{b}|{a}";
}
