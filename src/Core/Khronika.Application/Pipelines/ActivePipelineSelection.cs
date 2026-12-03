using Khronika.Application.Ports;

namespace Khronika.Application.Pipelines;

/// <summary>Чому саме цей конвеєр активний на сайті.</summary>
public static class ActiveSource
{
    /// <summary>Заданий у налаштуваннях застосунку.</summary>
    public const string Config = "config";

    /// <summary>Обраний користувачем.</summary>
    public const string Manual = "manual";

    /// <summary>Найкращий за останніми експериментами (режим «автоматично»).</summary>
    public const string Auto = "auto";

    /// <summary>Заданий конвеєр недоступний (немає моделі): взято найкращий із доступних.</summary>
    public const string Fallback = "fallback";
}

public static class ActivePipelineSelection
{
    /// <summary>
    /// Вибір активного конвеєра. <paramref name="stored"/> — вибір користувача (null — не обирав),
    /// <paramref name="best"/> — найкращий із доступних за експериментами (null, якщо їх ще не було).
    /// </summary>
    public static (PipelineDefinition? Pipeline, string Source) Choose(
        IReadOnlyList<PipelineDefinition> available, string configuredId, string? stored, PipelineDefinition? best)
    {
        var choice = stored ?? configuredId;
        if (choice == ActivePipelineChoice.Auto)
            return best is not null ? (best, ActiveSource.Auto) : (available.FirstOrDefault(), ActiveSource.Fallback);

        var chosen = available.FirstOrDefault(d => d.Id == choice);
        if (chosen is not null) return (chosen, stored is null ? ActiveSource.Config : ActiveSource.Manual);
        return (best ?? available.FirstOrDefault(), ActiveSource.Fallback);
    }
}
