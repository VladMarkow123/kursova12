using Khronika.Domain;
using Khronika.Domain.Text;

namespace Khronika.Application.Pipelines;

/// <summary>Ознаки статті, що рахуються один раз на корпус (а не для кожної пари з кандидатом).</summary>
public sealed class ArticleFeatures
{
    public required IReadOnlySet<string> TitleTerms { get; init; }
    public required IReadOnlySet<string> Numbers { get; init; }
    public required IReadOnlySet<string> Persons { get; init; }
    public required IReadOnlySet<string> Organizations { get; init; }
    public required IReadOnlySet<string> Locations { get; init; }

    public static ArticleFeatures Of(Article a, IReadOnlyList<EntityMention> entities) => new()
    {
        TitleTerms = TextNormalizer.Terms(a.Title).ToHashSet(),
        Numbers = TextNormalizer.Numbers(a.AnalysisText),
        Persons = entities.Where(e => e.Type == EntityType.Person).Select(e => e.Normalized).ToHashSet(),
        Organizations = entities.Where(e => e.Type == EntityType.Organization).Select(e => e.Normalized).ToHashSet(),
        Locations = entities.Where(e => e.Type == EntityType.Location).Select(e => e.Normalized).ToHashSet(),
    };
}

/// <summary>Вектор публікації + індекси ненульових компонент для розріджених представлень (TF-IDF).</summary>
public readonly record struct PubVector(float[] Dense, int[]? NonZero)
{
    public static PubVector Of(float[] v)
    {
        var nz = 0;
        foreach (var x in v) if (x != 0) nz++;
        if (nz > v.Length / 4) return new PubVector(v, null);
        var idx = new int[nz];
        for (int i = 0, k = 0; i < v.Length; i++) if (v[i] != 0) idx[k++] = i;
        return new PubVector(v, idx);
    }

    /// <summary>Скалярний добуток; для розрідженого вектора — O(ненульових) замість O(вимірності).</summary>
    public float Dot(float[] other)
    {
        if (NonZero is null) return VectorMath.Dot(Dense, other);
        var s = 0f;
        foreach (var i in NonZero) s += Dense[i] * other[i];
        return s;
    }
}

/// <summary>Обчислення ознак пари «публікація — подія» (спільне для B1/B2/B3 і навчання B3).</summary>
public static class FeatureBuilder
{
    public static Ports.EventMatchFeatures Build(Corpus corpus, Publication pub, PubVector v, NewsEvent ev)
    {
        var origin = pub.Origin;
        var mine = corpus.FeaturesOf(origin);
        var cosMax = float.MinValue;
        foreach (var member in ev.Vectors) cosMax = Math.Max(cosMax, v.Dot(member));

        return new Ports.EventMatchFeatures(
            CosCentroid: v.Dot(ev.Centroid),
            CosMaxMember: cosMax,
            CosOrigin: v.Dot(ev.OriginVector),
            EntityJaccardPerson: Jaccard(mine.Persons, ev.Persons),
            EntityJaccardOrganization: Jaccard(mine.Organizations, ev.Organizations),
            EntityJaccardLocation: Jaccard(mine.Locations, ev.Locations),
            NumbersOverlap: mine.Numbers.Count == 0 || ev.Numbers.Count == 0 ? 0
                : (double)mine.Numbers.Count(ev.Numbers.Contains) / mine.Numbers.Count,
            HoursToLast: Math.Abs((origin.PublishedAt - ev.LastArticleAt).TotalHours),
            HoursToFirst: Math.Abs((origin.PublishedAt - ev.FirstArticleAt).TotalHours),
            EventSizeLog: Math.Log(1 + ev.ArticleCountCached),
            EventSourceCount: ev.SourceIds.Count,
            SameSourceInEvent: ev.SourceIds.Contains(origin.SourceId) ? 1 : 0,
            TitleTokenJaccard: Jaccard(mine.TitleTerms, ev.OriginTitleTerms));
    }

    public static double Jaccard<T>(IReadOnlySet<T> a, IReadOnlySet<T> b)
    {
        if (a.Count == 0 && b.Count == 0) return 0;
        var (small, large) = a.Count <= b.Count ? (a, b) : (b, a);
        var inter = small.Count(large.Contains);
        return (double)inter / (a.Count + b.Count - inter);
    }
}
