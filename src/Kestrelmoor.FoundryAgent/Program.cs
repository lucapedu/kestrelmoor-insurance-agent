// Kestrelmoor Foundry twin: the pro-code version of the Copilot Studio agent.
//
//   dotnet run --project src/Kestrelmoor.FoundryAgent -- deploy          create a new agent version
//   dotnet run --project src/Kestrelmoor.FoundryAgent -- ask "question"  one question, prints tools + sources
//   dotnet run --project src/Kestrelmoor.FoundryAgent -- chat            multi-turn conversation
//   dotnet run --project src/Kestrelmoor.FoundryAgent -- deploy-multi    F7: create the triage and quoting agents
//   dotnet run --project src/Kestrelmoor.FoundryAgent -- multi "question"  F7: triage routes to a specialist agent
//
// Sign in first with `az login` (lab tenant). No keys: everything uses Entra ID.

using System.ClientModel;
using Azure.AI.Extensions.OpenAI;
using Azure.AI.Projects;
using Azure.Identity;
using Kestrelmoor.FoundryAgent;
using OpenAI.Responses;

var settings = AgentSettings.FromEnvironment();
var credential = new DefaultAzureCredential(new DefaultAzureCredentialOptions { ExcludeInteractiveBrowserCredential = true });
var project = new AIProjectClient(settings.ProjectEndpoint, credential);

try
{
    switch (args.FirstOrDefault()?.ToLowerInvariant())
    {
        case "deploy":
            var version = await AgentFactory.DeployAsync(project, settings);
            Console.WriteLine($"Agent '{version.Name}' version {version.Version} created.");
            return 0;

        case "ask" when args.Length > 1:
            var responses = project.ProjectOpenAIClient.GetProjectResponsesClientForAgent(new AgentReference(settings.AgentName));
            ResponseResult answer = await responses.CreateResponseAsync(new CreateResponseOptions
            {
                InputItems = { ResponseItem.CreateUserMessageItem(string.Join(' ', args.Skip(1))) },
            });
            ResponsePrinter.Print(answer);
            return 0;

        case "deploy-multi":
            var (triage, quoter) = await MultiAgent.DeployAsync(project, settings);
            Console.WriteLine($"Agent '{triage.Name}' version {triage.Version} created.");
            Console.WriteLine($"Agent '{quoter.Name}' version {quoter.Version} created.");
            return 0;

        case "multi" when args.Length > 1:
            await MultiAgent.RunAsync(project, settings, string.Join(' ', args.Skip(1)));
            return 0;

        case "chat":
            var chat = project.ProjectOpenAIClient.GetProjectResponsesClientForAgent(new AgentReference(settings.AgentName));
            string? previousId = null;
            Console.WriteLine("Kestrelmoor twin. Type a question, or an empty line to quit.");
            while (true)
            {
                Console.Write("\nYou: ");
                var input = Console.ReadLine();
                if (string.IsNullOrWhiteSpace(input)) return 0;
                ResponseResult turn = await chat.CreateResponseAsync(new CreateResponseOptions
                {
                    PreviousResponseId = previousId, // keeps the conversation on the service side
                    InputItems = { ResponseItem.CreateUserMessageItem(input) },
                });
                previousId = turn.Id;
                ResponsePrinter.Print(turn);
            }

        default:
            Console.Error.WriteLine("Usage: deploy | ask \"question\" | chat | deploy-multi | multi \"question\"");
            return 1;
    }
}
catch (ClientResultException ex)
{
    // Service errors (failed tool call, permissions, quota) as one readable line, not a stack trace.
    Console.ForegroundColor = ConsoleColor.Red;
    Console.Error.WriteLine($"Foundry returned HTTP {ex.Status}: {ex.Message.Split('\n')[0]}");
    Console.ResetColor();
    Console.Error.WriteLine($"Details: Foundry portal > Agents > {settings.AgentName} > Traces.");
    return 2;
}
