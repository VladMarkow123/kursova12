using System.Text.Json;
using Khronika.Application.Ports;

namespace Khronika.Hosting;

/// <summary>Вибір активного конвеєра в JSON-файлі (<c>data/active-pipeline.json</c>), щоб переживав перезапуск.</summary>
public sealed class JsonActivePipelineStore : IActivePipelineStore
{
    private sealed record Document(string? Choice);

    private readonly string _path;
    private readonly object _sync = new();
    private string? _choice;

    public JsonActivePipelineStore(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path)) _choice = JsonSerializer.Deserialize<Document>(File.ReadAllText(path))?.Choice;
        }
        catch (JsonException) { _choice = null; }
    }

    public string? Get()
    {
        lock (_sync) return _choice;
    }

    public void Set(string? choice)
    {
        lock (_sync)
        {
            _choice = choice;
            if (choice is null)
            {
                if (File.Exists(_path)) File.Delete(_path);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            File.WriteAllText(_path, JsonSerializer.Serialize(new Document(choice)));
        }
    }
}
