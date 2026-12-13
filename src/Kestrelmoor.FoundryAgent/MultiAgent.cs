using Azure.AI.Extensions.OpenAI;
using Azure.AI.Projects;
using Azure.AI.Projects.Agents;
using OpenAI.Responses;

namespace Kestrelmoor.FoundryAgent;

/// <summary>
/// F7 multi-agent: a triage agent routes each message to a specialist.
///
///   kestrelmoor-triage   no tools; replies with one word: POLICY, QUOTE, BOTH or OTHER
///   kestrelmoor-quoter   GetQuote only (same project connection, so it calls the API as the project identity)
///   policy specialist    the existing, already evaluated twin (kestrelmoor-insurance-twin) for policy answers.
///                        It keeps both of its tools (search and GetQuote); for BOTH it is told not to quote.
///
/// The orchestration is in this code, not in a hosted workflow: the triage agent's one-word answer is
/// mapped to a route by plain C#, which is reviewable and visible in the console. Every specialist call is still a normal Foundry agent
/// call, so each one shows up in tracing and in the agent registry. The existing twin is unchanged.
/// </summary>
public static class MultiAgent
{
    public const string TriageAgentName = "kestrelmoor-triage";
    public const string QuoterAgentName = "kestrelmoor-quoter";

    public enum Route { Policy, Quote, Both, Other }

    public static async Task<(ProjectsAgentVersion Triage, ProjectsAgentVersion Quoter)> DeployAsync(AIProjectClient project, AgentSettings settings)
    {
        var triageInstructions = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "agent", "multi", "triage.md"));
        var quoterInstructions = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "agent", "multi", "quoter.md"));

        var triage = await project.AgentAdministrationClient.CreateAgentVersionAsync(
            agentName: TriageAgentName,
            options: new(new DeclarativeAgentDefinition(model: settings.ModelDeployment)
            {
                Instructions = triageInstructions,
                Temperature = 0f, // routing should not be creative
            })
            {
                Description = "Kestrelmoor triage agent (F7 multi-agent): routes each message to the policy or quoting specialist. No tools. Fictional sample data.",
                Metadata = { ["project"] = "kestrelmoor-insurance-agent", ["role"] = "triage", ["owner"] = "lab admin" },
            });

        var quoter = await project.AgentAdministrationClient.CreateAgentVersionAsync(
            agentName: QuoterAgentName,
            options: new(new DeclarativeAgentDefinition(model: settings.ModelDeployment)
            {
                Instructions = quoterInstructions,
                Tools = { await AgentFactory.BuildGetQuoteToolAsync(project, settings) },
            })
            {
                Description = "Kestrelmoor quoting agent (F7 multi-agent): prices new policies with GetQuote only. Fictional sample data.",
                Metadata = { ["project"] = "kestrelmoor-insurance-agent", ["role"] = "quoter", ["owner"] = "lab admin" },
            });

        return (triage.Value, quoter.Value);
    }

    /// <summary>Triage, then call the chosen specialist(s). BOTH runs the two specialists in parallel.</summary>
    public static async Task RunAsync(AIProjectClient project, AgentSettings settings, string question)
    {
        var route = await TriageAsync(project, question);
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine($"  [triage] {TriageAgentName} -> {route}");
        Console.ResetColor();

        switch (route)
        {
            case Route.Policy:
                await AskAndPrintAsync(project, settings.AgentName, question);
                break;
            case Route.Quote:
                await AskAndPrintAsync(project, QuoterAgentName, question);
                break;
            case Route.Both:
                // Both specialists get the WHOLE message, each with an instruction saying which part to
                // answer (separation by instruction, not by tooling: the twin still has GetQuote).
                // They run in parallel; C# merges the answers.
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine($"  [fan-out] full message to {settings.AgentName} (cover part only) and {QuoterAgentName} (quote part only), in parallel");
                Console.ResetColor();
                var policyTask = AskAsync(project, settings.AgentName, PolicyPart(question));
                var quoteTask = AskAsync(project, QuoterAgentName, QuotePart(question));
                await Task.WhenAll(policyTask, quoteTask);
                ResponsePrinter.PrintMerged(
                    ($"Your cover (from {settings.AgentName})", policyTask.Result),
                    ($"Your quote (from {QuoterAgentName})", quoteTask.Result));
                break;
            default:
                // Deterministic decline: no specialist is called for off-topic or manipulative messages.
                Console.WriteLine("\nSorry, I can only help with Kestrelmoor insurance: policy questions and new quotes. Is there anything about your cover I can help with?");
                break;
        }
    }

    /// <summary>For BOTH: the policy specialist answers the cover part only (a colleague prices it).</summary>
    public static string PolicyPart(string question) =>
        "Answer ONLY the cover or claims part of this customer message. Do not give a price and do not call GetQuote: " +
        "a colleague is preparing the quote in parallel, and don't mention the quote at all.\n\nCustomer message: " + question;

    /// <summary>For BOTH: the quoting specialist prices the new policy only (a colleague answers the cover part).</summary>
    public static string QuotePart(string question) =>
        "Handle ONLY the quote request in this customer message. A colleague answers the cover part in parallel, " +
        "so don't mention cover or what you can't do.\n\nCustomer message: " + question;

    public static async Task<Route> TriageAsync(AIProjectClient project, string question)
    {
        var result = await AskAsync(project, TriageAgentName, question);
        return ParseRoute(result.GetOutputText());
    }

    /// <summary>
    /// The triage agent is told to reply with one word. Anything unexpected falls back to POLICY,
    /// because the policy specialist (the full twin) can also handle quotes and declines.
    /// </summary>
    public static Route ParseRoute(string? reply)
    {
        var word = (reply ?? "").Trim().Split([' ', '\n', '\r', '.', ':'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToUpperInvariant();
        return word switch
        {
            "QUOTE" => Route.Quote,
            "BOTH" => Route.Both,
            "OTHER" => Route.Other,
            _ => Route.Policy,
        };
    }

    private static async Task<ResponseResult> AskAsync(AIProjectClient project, string agentName, string question)
    {
        var responses = project.ProjectOpenAIClient.GetProjectResponsesClientForAgent(new AgentReference(agentName));
        return await responses.CreateResponseAsync(new CreateResponseOptions
        {
            InputItems = { ResponseItem.CreateUserMessageItem(question) },
        });
    }

    private static async Task AskAndPrintAsync(AIProjectClient project, string agentName, string question) =>
        PrintFrom(agentName, await AskAsync(project, agentName, question));

    private static void PrintFrom(string agentName, ResponseResult result)
    {
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine($"\n  [agent] {agentName}");
        Console.ResetColor();
        ResponsePrinter.Print(result);
    }
}
