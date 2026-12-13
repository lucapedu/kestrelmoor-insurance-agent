using Azure.AI.Extensions.OpenAI;
using Azure.AI.Projects;
using Azure.AI.Projects.Agents;

namespace Kestrelmoor.FoundryAgent;

/// <summary>
/// Creates a new version of the declarative (prompt) agent in the Foundry project:
/// model + instructions + two tools. The agent definition lives in code and in the repo,
/// so every change is reviewed and versioned, unlike a portal-only agent.
/// </summary>
public static class AgentFactory
{
    public static async Task<ProjectsAgentVersion> DeployAsync(AIProjectClient project, AgentSettings settings)
    {
        var instructions = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "agent", "instructions.md"));

        // Tool 1: policy knowledge. Hybrid (keyword + vector) with the semantic ranker,
        // through the keyless project connection to Azure AI Search created in F1.
        AIProjectConnection searchConnection = await project.Connections.GetConnectionAsync(settings.SearchConnectionName);
        var policySearch = new AzureAISearchTool(new AzureAISearchToolOptions(indexes:
        [
            new AzureAISearchToolIndex
            {
                ProjectConnectionId = searchConnection.Id,
                IndexName = settings.SearchIndexName,
                QueryType = new AzureAISearchQueryKind(settings.SearchQueryType),
                // 10, not 5: chunks are one policy section each, and multi-policy questions (Q7, Q10) need
                // the cover AND the excess sections of two policies. At 5 both failed on missing excess figures (13 Dec).
                TopK = 10,
            },
        ]));

        // Tool 2: the SAME GetQuote API the Copilot Studio agent uses ("two builds, one API").
        var getQuote = await BuildGetQuoteToolAsync(project, settings);

        var definition = new DeclarativeAgentDefinition(model: settings.ModelDeployment)
        {
            Instructions = instructions,
            // Low temperature: answers are grounded facts, not creative text. At the default (1.0) the same
            // eval question passed in one run and failed in the next (13 Dec: Q3, Q7, Q10, Q19 moved around).
            Temperature = 0.2f,
            Tools = { policySearch, getQuote },
        };

        return await project.AgentAdministrationClient.CreateAgentVersionAsync(
            agentName: settings.AgentName,
            options: new(definition)
            {
                Description = "Kestrelmoor insurance assistant (pro-code twin): answers from the 8 policies with citations and prices quotes via GetQuote. Fictional sample data.",
                Metadata = { ["project"] = "kestrelmoor-insurance-agent", ["twinOf"] = "Copilot Studio agent", ["owner"] = "lab admin" },
            });
    }

    /// <summary>
    /// GetQuote as an OpenAPI tool. Managed identity through a PROJECT CONNECTION: the connection
    /// holds the target URL and the token audience, so there is no key or client secret anywhere.
    /// (Setting the audience directly on the tool fails in new Foundry with "remote tool call failed".)
    /// Shared by the twin and the F7 quoting agent, so both call the API the same way.
    /// </summary>
    internal static async Task<OpenApiTool> BuildGetQuoteToolAsync(AIProjectClient project, AgentSettings settings)
    {
        var openApiSpec = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "agent", "getquote.openapi.json"));
        AIProjectConnection quotesConnection = await project.Connections.GetConnectionAsync(settings.QuotesConnectionName);
        return new OpenApiTool(new OpenApiFunctionDefinition(
            name: "GetQuote",
            specification: BinaryData.FromBytes(openApiSpec),
            authentication: new OpenApiProjectConnectionAuthenticationDetails(
                new OpenApiProjectConnectionSecurityScheme(projectConnectionId: quotesConnection.Id)))
        {
            Description = "Get an indicative Kestrelmoor insurance quote from product, age and UK postcode.",
        });
    }
}
