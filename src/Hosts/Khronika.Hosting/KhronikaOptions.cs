using Khronika.Application;

namespace Khronika.Hosting;

public enum DataSourceMode { Fixtures, Rss }

public sealed class KhronikaOptions
{
    public const string Section = "Khronika";

    /// <summary>fixtures — синтетичні дані з відомою істиною; rss — реальні стрічки.</summary>
    public DataSourceMode DataSource { get; set; } = DataSourceMode.Fixtures;

    /// <summary>Каталог даних (БД, моделі, артефакти). За замовчуванням — data/ у корені репозиторію.</summary>
    public string? DataDirectory { get; set; }

    public int RefreshMinutes { get; set; } = 30;
    public int FetchMinutes { get; set; } = 15;
    public bool ExtractFullText { get; set; }

    /// <summary>Брати og:image зі сторінки, якщо RSS не дає картинки (одна легка загрузка head сторінки).</summary>
    public bool FetchMissingImages { get; set; } = true;
    public int FixtureSeed { get; set; } = 2;

    public PipelineOptions Pipelines { get; set; } = PipelineOptions.Default();

    public string ResolveDataDirectory()
    {
        if (!string.IsNullOrWhiteSpace(DataDirectory)) return Path.GetFullPath(DataDirectory);
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Khronika.slnx"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? AppContext.BaseDirectory, "data");
    }
}

public sealed record DataPaths(string Root)
{
    public string Database(DataSourceMode mode) => Path.Combine(Root, mode == DataSourceMode.Fixtures ? "khronika-fixtures-v2.db" : "khronika.db");
    public string Models => Path.Combine(Root, "models");
    public string Thresholds => Path.Combine(Models, "thresholds.json");
    public string ActivePipeline => Path.Combine(Root, "active-pipeline.json");
    public string Artifacts => Path.Combine(Root, "..", "artifacts");
    public string E5Base => Path.Combine(Models, "e5-small-int8");
    public string E5FineTuned => Path.Combine(Models, "e5-uk-news-ft-v1");
}
