namespace Kestrelmoor.FoundryAgent;

/// <summary>
/// Everything environment-specific in one place. Defaults match the lab deployment
/// (infra/foundry.bicep outputs); override with environment variables in other environments.
/// None of these are secrets: access is controlled by Entra ID and RBAC, not by keys.
/// </summary>
public sealed record AgentSettings(
    Uri ProjectEndpoint,
    string AgentName,
    string ModelDeployment,
    string SearchConnectionName,
    string SearchIndexName,
    string QuotesConnectionName,
    string SearchQueryType)
{
    public static AgentSettings FromEnvironment() => new(
        new Uri(Env("FOUNDRY_PROJECT_ENDPOINT", "https://kmfoundry-s2akdlt3.services.ai.azure.com/api/projects/kestrelmoor-twin")),
        Env("FOUNDRY_AGENT_NAME", "kestrelmoor-insurance-twin"),
        Env("FOUNDRY_MODEL_DEPLOYMENT", "gpt-4.1-mini"),
        Env("FOUNDRY_SEARCH_CONNECTION", "kestrelmoor-search"),
        Env("FOUNDRY_SEARCH_INDEX", "kestrelmoor-policies"),
        // Project connection (managed identity) holding the GetQuote base URL and the
        // token audience (App ID URI of the "Kestrelmoor Quotes API" app registration).
        Env("FOUNDRY_QUOTES_CONNECTION", "kestrelmoor-quotes"),
        // vector_semantic_hybrid in normal use; "simple" (keyword only) isolates permission
        // problems from vector/semantic configuration problems when troubleshooting.
        Env("FOUNDRY_SEARCH_QUERY_TYPE", "vector_semantic_hybrid"));

    private static string Env(string name, string fallback) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : fallback;
}
