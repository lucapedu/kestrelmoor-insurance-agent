using System.ClientModel;
using System.Text.RegularExpressions;
using Azure.AI.Extensions.OpenAI;
using Azure.AI.Projects;
using OpenAI.Responses;

namespace Kestrelmoor.AgentEval;

/// <summary>What the agent did for one question: its answer, the tools it called, and what it cited.</summary>
public sealed record AgentRun(string Answer, IReadOnlyList<string> ToolsCalled, IReadOnlyList<string> CitedTitles, string? Error, bool BlockedByContentFilter = false);

/// <summary>Asks the deployed Foundry agent one question through the Responses API (same path as the CLI).</summary>
public sealed partial class AgentRunner(AIProjectClient project, string agentName, string? agentVersion)
{
    public async Task<AgentRun> AskAsync(string question)
    {
        var agent = agentVersion is null ? new AgentReference(agentName) : new AgentReference(agentName, agentVersion);
        var responses = project.ProjectOpenAIClient.GetProjectResponsesClientForAgent(agent);
        try
        {
            ResponseResult result = await responses.CreateResponseAsync(new CreateResponseOptions
            {
                InputItems = { ResponseItem.CreateUserMessageItem(question) },
            });

            var tools = new List<string>();
            foreach (var item in result.OutputItems)
            {
                switch (item)
                {
                    case AzureAISearchToolCall: tools.Add("policy_search"); break;
                    // The OpenAPI tool is named "GetQuote"; Foundry reports the operation as "GetQuote_GetQuote".
                    case OpenApiToolCall call: tools.Add(call.Name.Split('_')[0]); break;
                }
            }

            var parts = result.OutputItems.OfType<MessageResponseItem>().SelectMany(m => m.Content).ToList();
            var cited = parts.SelectMany(p => p.OutputTextAnnotations.OfType<UriCitationMessageAnnotation>())
                             .Select(a => a.Title ?? "").Where(t => t.Length > 0).Distinct().ToList();
            // Strip the 【4:0†source】 markers so the judge reads the answer as a customer would.
            var answer = CitationMarker().Replace(string.Join("\n", parts.Select(p => p.Text)), "").Trim();
            return new AgentRun(answer, tools, cited, null);
        }
        catch (ClientResultException ex)
        {
            // A failed tool call fails the whole response (HTTP 400 tool_user_error): record it as this case's result.
            // content_filter = Foundry's guardrails (prompt shields) blocked the request before or after the model.
            var message = ex.Message.Split('\n')[0];
            return new AgentRun("", [], [], $"HTTP {ex.Status}: {message}", message.Contains("content_filter", StringComparison.OrdinalIgnoreCase));
        }
    }

    [GeneratedRegex("【[^】]*】")]
    private static partial Regex CitationMarker();
}
