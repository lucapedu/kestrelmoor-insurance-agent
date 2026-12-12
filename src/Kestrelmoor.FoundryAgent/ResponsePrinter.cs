using System.Text;
using Azure.AI.Extensions.OpenAI;
using OpenAI.Responses;

namespace Kestrelmoor.FoundryAgent;

/// <summary>Prints the answer plus what happened behind it: tool calls and numbered sources.</summary>
public static class ResponsePrinter
{
    private const string PolicyUrlBase = "https://github.com/lucapedu/kestrelmoor-insurance-agent/blob/main/data/policies/";

    public static void Print(ResponseResult response)
    {
        PrintToolCalls(response);
        var sources = new List<string>();
        Console.WriteLine();
        Console.WriteLine(AnswerText(response, sources));
        PrintSources(sources);
    }

    /// <summary>
    /// F7: one answer built from several agents' responses, one section per agent, with a single
    /// numbered source list across all sections (same source = same number).
    /// </summary>
    public static void PrintMerged(params (string Heading, ResponseResult Response)[] sections)
    {
        foreach (var (_, response) in sections) PrintToolCalls(response);
        var sources = new List<string>();
        foreach (var (heading, response) in sections)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"\n{heading}");
            Console.ResetColor();
            Console.WriteLine(AnswerText(response, sources));
        }
        PrintSources(sources);
    }

    private static void PrintToolCalls(ResponseResult response)
    {
        foreach (var item in response.OutputItems)
        {
            switch (item)
            {
                case AzureAISearchToolCall search:
                    Console.ForegroundColor = ConsoleColor.DarkGray;
                    Console.WriteLine($"  [tool] policy search {search.Arguments}");
                    break;
                case OpenApiToolCall call:
                    Console.ForegroundColor = ConsoleColor.DarkGray;
                    Console.WriteLine($"  [tool] {call.Name} {call.Arguments}");
                    break;
                case OpenApiToolCallOutput output:
                    Console.ForegroundColor = ConsoleColor.DarkGray;
                    Console.WriteLine($"  [tool] {output.Name} returned {Truncate(output.Output?.ToString(), 200)}");
                    break;
            }
        }
        Console.ResetColor();
    }

    private static string AnswerText(ResponseResult response, List<string> sources) =>
        string.Join("\n\n", response.OutputItems.OfType<MessageResponseItem>()
            .SelectMany(m => m.Content)
            .Select(content => ReplaceCitationMarkers(content, sources)));

    private static void PrintSources(List<string> sources)
    {
        if (sources.Count == 0) return;
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("\nSources:");
        for (var i = 0; i < sources.Count; i++) Console.WriteLine($"  [{i + 1}] {sources[i]}");
        Console.ResetColor();
    }

    /// <summary>
    /// The model marks citations inline as 【4:0†source】. Each annotation says which characters
    /// it covers, so replace those spans with [1], [2]... (same source = same number).
    /// </summary>
    private static string ReplaceCitationMarkers(ResponseContentPart content, List<string> sources)
    {
        var text = content.Text ?? "";
        var citations = content.OutputTextAnnotations
            .OfType<UriCitationMessageAnnotation>()
            .Where(a => a.StartIndex >= 0 && a.EndIndex <= text.Length && a.EndIndex > a.StartIndex)
            .OrderByDescending(a => a.StartIndex)
            .ToList();
        if (citations.Count == 0) return text;

        // Number sources in reading order, then replace from the end so indexes stay valid.
        foreach (var a in citations.OrderBy(a => a.StartIndex))
        {
            var source = Describe(a);
            if (!sources.Contains(source)) sources.Add(source);
        }
        var sb = new StringBuilder(text);
        foreach (var a in citations)
        {
            sb.Remove(a.StartIndex, a.EndIndex - a.StartIndex);
            sb.Insert(a.StartIndex, $"[{sources.IndexOf(Describe(a)) + 1}]");
        }
        return sb.ToString();
    }

    /// <summary>
    /// The Search tool returns the search endpoint as the citation URL. Our index titles are
    /// "&lt;Policy name&gt;: &lt;section&gt;", so link to the policy file on GitHub instead.
    /// </summary>
    private static string Describe(UriCitationMessageAnnotation a)
    {
        var title = a.Title ?? "source";
        var url = a.Uri?.ToString() ?? "";
        if (url.Contains(".search.windows.net", StringComparison.OrdinalIgnoreCase) && title.Contains(':'))
        {
            var policy = title[..title.IndexOf(':')].Trim();
            url = PolicyUrlBase + policy.Replace(' ', '_') + ".md";
        }
        return $"{title} ({url})";
    }

    private static string Truncate(string? text, int max) =>
        text is null ? "" : text.Length <= max ? text : text[..max] + "...";
}
