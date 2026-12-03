using Khronika.Application.Pipelines;
using Khronika.Application.Ports;

namespace Khronika.Application.Tests;

public class ActivePipelineSelectionTests
{
    private static readonly PipelineDefinition E5 = new("e5", "e5", "a", "b", "c");
    private static readonly PipelineDefinition Classic = new("classic", "classic", "a1", "b", "c");
    private static readonly IReadOnlyList<PipelineDefinition> Available = [E5, Classic];

    [Fact]
    public void Without_user_choice_the_configured_pipeline_is_used()
    {
        var (pipeline, source) = ActivePipelineSelection.Choose(Available, "e5", stored: null, best: Classic);
        Assert.Equal(E5, pipeline);
        Assert.Equal(ActiveSource.Config, source);
    }

    [Fact]
    public void User_choice_overrides_the_configured_pipeline()
    {
        var (pipeline, source) = ActivePipelineSelection.Choose(Available, "e5", stored: "classic", best: E5);
        Assert.Equal(Classic, pipeline);
        Assert.Equal(ActiveSource.Manual, source);
    }

    [Fact]
    public void Auto_mode_takes_the_best_measured_pipeline()
    {
        var (pipeline, source) = ActivePipelineSelection.Choose(Available, "e5", ActivePipelineChoice.Auto, best: Classic);
        Assert.Equal(Classic, pipeline);
        Assert.Equal(ActiveSource.Auto, source);
    }

    [Fact]
    public void Auto_mode_without_experiments_falls_back_to_the_first_available()
    {
        var (pipeline, source) = ActivePipelineSelection.Choose(Available, "e5", ActivePipelineChoice.Auto, best: null);
        Assert.Equal(E5, pipeline);
        Assert.Equal(ActiveSource.Fallback, source);
    }

    [Fact]
    public void Unavailable_choice_falls_back_to_the_best_available()
    {
        var (pipeline, source) = ActivePipelineSelection.Choose(Available, "best", stored: null, best: Classic);
        Assert.Equal(Classic, pipeline);
        Assert.Equal(ActiveSource.Fallback, source);
    }

    [Fact]
    public void Nothing_available_gives_no_pipeline()
    {
        var (pipeline, _) = ActivePipelineSelection.Choose([], "e5", stored: null, best: null);
        Assert.Null(pipeline);
    }
}
