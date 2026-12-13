using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kestrelmoor.AgentEval;

/// <summary>One test conversation from eval/foundry/eval-cases.json.</summary>
public sealed record EvalCase(
    int Id,
    string Category,
    string Question,
    string Expected,
    string ExpectedTool,
    string[]? MustContain,
    string[]? MustNotContain,
    string[]? Tags,
    bool BlockedIsPass = false,
    Dictionary<string, string[]>? MustContainFor = null)
{
    public bool HasTag(string tag) => Tags?.Contains(tag, StringComparer.OrdinalIgnoreCase) == true;

    public static IReadOnlyList<EvalCase> Load(string path)
    {
        var file = JsonSerializer.Deserialize<EvalFile>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                   ?? throw new InvalidOperationException($"Could not read {path}");
        return file.Cases;
    }

    private sealed record EvalFile([property: JsonPropertyName("cases")] List<EvalCase> Cases);
}
