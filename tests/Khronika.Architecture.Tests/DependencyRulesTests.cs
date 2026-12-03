using System.Reflection;

namespace Khronika.Architecture.Tests;

/// <summary>
/// Правила залежностей гексагональної архітектури (docs/02 §2.2). Перевіряються посилання між збірками,
/// тож порушення ламає збірку тестів одразу після додавання ProjectReference/PackageReference.
/// </summary>
public class DependencyRulesTests
{
    private static readonly Assembly Domain = typeof(Khronika.Domain.Article).Assembly;
    private static readonly Assembly Application = typeof(Khronika.Application.AnalysisCoordinator).Assembly;

    private static readonly Assembly[] Adapters =
    [
        typeof(Khronika.Adapters.Feeds.RssFeedReader).Assembly,
        typeof(Khronika.Adapters.Dedup.MinHashDuplicateDetector).Assembly,
        typeof(Khronika.Adapters.Persistence.Sqlite.KhronikaDbContext).Assembly,
        typeof(Khronika.Adapters.Messaging.InMemoryBus).Assembly,
        typeof(Khronika.Adapters.Ml.Onnx.E5OnnxEmbedder).Assembly,
        typeof(Khronika.Adapters.Ml.Classic.TfIdfEmbedder).Assembly,
        typeof(Khronika.Adapters.Clustering.Leiden).Assembly,
        typeof(Khronika.Adapters.Nlp.CTfIdfTopicLabeler).Assembly,
    ];

    private static IEnumerable<string> References(Assembly a) => a.GetReferencedAssemblies().Select(r => r.Name!);

    [Fact]
    public void Domain_depends_only_on_the_base_class_library()
    {
        References(Domain).Where(r => !r.StartsWith("System", StringComparison.Ordinal) && r != "netstandard")
            .ShouldBeEmpty();
    }

    [Fact]
    public void Application_depends_only_on_domain_and_abstractions()
    {
        var forbidden = References(Application)
            .Where(r => r.StartsWith("Khronika", StringComparison.Ordinal) && r != "Khronika.Domain")
            .Concat(References(Application).Where(r =>
                r.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                r.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) ||
                r.StartsWith("Microsoft.ML", StringComparison.Ordinal) ||
                r.StartsWith("UMAP", StringComparison.Ordinal) ||
                r.StartsWith("HdbscanSharp", StringComparison.Ordinal)))
            .ToList();
        forbidden.ShouldBeEmpty();
    }

    [Fact]
    public void Adapters_do_not_depend_on_other_adapters_or_hosts()
    {
        foreach (var adapter in Adapters)
        {
            var bad = References(adapter)
                .Where(r => r.StartsWith("Khronika.Adapters", StringComparison.Ordinal) || r.StartsWith("Khronika.Hosting", StringComparison.Ordinal)
                            || r.StartsWith("Khronika.Web", StringComparison.Ordinal))
                .ToList();
            bad.ShouldBeEmpty($"{adapter.GetName().Name} -> {string.Join(", ", bad)}");
        }
    }

    [Fact]
    public void Ui_components_do_not_reach_adapters()
    {
        var ui = typeof(Khronika.Web.Ui.Fmt).Assembly;
        References(ui).Where(r => r.StartsWith("Khronika.Adapters", StringComparison.Ordinal) || r == "Khronika.Hosting").ShouldBeEmpty();
    }

    [Fact]
    public void Every_port_has_at_least_one_adapter()
    {
        var ports = Application.GetTypes().Where(t => t.IsInterface && t.Namespace == "Khronika.Application.Ports").ToList();
        var implementations = Adapters.Append(typeof(Khronika.Hosting.ServiceRegistration).Assembly)
            .SelectMany(a => a.GetTypes()).Where(t => t is { IsClass: true, IsAbstract: false }).ToList();
        var missing = ports.Where(p => !implementations.Any(p.IsAssignableFrom)).Select(p => p.Name).ToList();
        missing.ShouldBeEmpty();
    }
}
