// Builds the "kestrelmoor-policies" index in Azure AI Search for the Foundry twin:
// hybrid (keyword + vector) retrieval with the semantic ranker, and a vectorizer
// so Search embeds queries itself (with its managed identity, no keys).
//
// Usage (from the repo root, signed in with `az login`):
//   dotnet run --project tools/Kestrelmoor.PolicyIndexer -- <searchName> <foundryName>

using Azure.AI.OpenAI;
using Azure.Identity;
using Azure.Search.Documents;
using Azure.Search.Documents.Indexes;
using Azure.Search.Documents.Indexes.Models;
using Azure.Search.Documents.Models;
using Kestrelmoor.PolicyIndexer;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: dotnet run --project tools/Kestrelmoor.PolicyIndexer -- <searchName> <foundryName> [policiesFolder]");
    return 1;
}

var searchEndpoint = new Uri($"https://{args[0]}.search.windows.net");
var openAiEndpoint = new Uri($"https://{args[1]}.openai.azure.com");
var policiesFolder = args.Length > 2 ? args[2] : Path.Combine("data", "policies");
const string indexName = "kestrelmoor-policies";
const string embeddingDeployment = "text-embedding-3-large";
const int dimensions = 3072;
const string urlBase = "https://github.com/lucapedu/kestrelmoor-insurance-agent/blob/main/data/policies";

// Keyless: uses your `az login` locally and the workload identity in GitHub Actions.
var credential = new DefaultAzureCredential(new DefaultAzureCredentialOptions { ExcludeInteractiveBrowserCredential = true });

// 1. Create or update the index definition.
var index = new SearchIndex(indexName)
{
    Fields =
    {
        new SimpleField("id", SearchFieldDataType.String) { IsKey = true },
        new SearchableField("title") { IsFilterable = true },
        new SearchableField("policy") { IsFilterable = true, IsFacetable = true },
        new SearchableField("section") { IsFilterable = true },
        new SearchableField("content") { AnalyzerName = LexicalAnalyzerName.EnMicrosoft },
        new SimpleField("url", SearchFieldDataType.String),
        new VectorSearchField("contentVector", dimensions, "vector-profile"),
    },
    VectorSearch = new VectorSearch
    {
        Algorithms = { new HnswAlgorithmConfiguration("hnsw") },
        Profiles = { new VectorSearchProfile("vector-profile", "hnsw") { VectorizerName = "foundry-embeddings" } },
        Vectorizers =
        {
            // No key and no identity set = Search uses its system-assigned managed identity.
            new AzureOpenAIVectorizer("foundry-embeddings")
            {
                Parameters = new AzureOpenAIVectorizerParameters
                {
                    ResourceUri = openAiEndpoint,
                    DeploymentName = embeddingDeployment,
                    ModelName = AzureOpenAIModelName.TextEmbedding3Large,
                },
            },
        },
    },
    SemanticSearch = new SemanticSearch
    {
        DefaultConfigurationName = "default",
        Configurations =
        {
            new SemanticConfiguration("default", new SemanticPrioritizedFields
            {
                TitleField = new SemanticField("title"),
                ContentFields = { new SemanticField("content") },
                KeywordsFields = { new SemanticField("policy") },
            }),
        },
    },
};

var indexClient = new SearchIndexClient(searchEndpoint, credential);
await indexClient.CreateOrUpdateIndexAsync(index);
Console.WriteLine($"Index '{indexName}' is ready.");

// 2. Chunk the policies (one chunk per section).
var chunks = Directory.GetFiles(policiesFolder, "*.md")
    .OrderBy(f => f)
    .SelectMany(f => PolicyChunker.Chunk(Path.GetFileName(f), File.ReadAllText(f), urlBase))
    .ToList();
Console.WriteLine($"{chunks.Count} chunks from {chunks.Select(c => c.Policy).Distinct().Count()} policies.");

// 3. Embed them with the Foundry embedding deployment (Entra auth).
var embeddings = new AzureOpenAIClient(openAiEndpoint, credential).GetEmbeddingClient(embeddingDeployment);
var vectors = (await embeddings.GenerateEmbeddingsAsync(chunks.Select(c => c.Content).ToList())).Value;

// 4. Upload (merge-or-upload, so re-running is safe).
var searchClient = indexClient.GetSearchClient(indexName);
var documents = chunks.Select((c, i) => new SearchDocument
{
    ["id"] = c.Id,
    ["title"] = c.Title,
    ["policy"] = c.Policy,
    ["section"] = c.Section,
    ["content"] = c.Content,
    ["url"] = c.Url,
    ["contentVector"] = vectors[i].ToFloats().ToArray(),
});
var result = await searchClient.MergeOrUploadDocumentsAsync(documents);
Console.WriteLine($"Uploaded {result.Value.Results.Count(r => r.Succeeded)} of {chunks.Count} chunks.");

// 5. Smoke test: hybrid + semantic query. The vector half is embedded by Search itself,
//    which proves the Search -> Foundry managed-identity link works.
await Task.Delay(TimeSpan.FromSeconds(2)); // let the new documents become searchable
const string question = "What is the excess for a 9 year old dog, and is there a co-payment?";
var options = new SearchOptions
{
    Size = 3,
    QueryType = SearchQueryType.Semantic,
    SemanticSearch = new SemanticSearchOptions { SemanticConfigurationName = "default" },
    VectorSearch = new VectorSearchOptions
    {
        Queries = { new VectorizableTextQuery(question) { KNearestNeighborsCount = 10, Fields = { "contentVector" } } },
    },
    Select = { "title", "url" },
};
Console.WriteLine($"\nTest question: {question}");
await foreach (var hit in (await searchClient.SearchAsync<SearchDocument>(question, options)).Value.GetResultsAsync())
{
    Console.WriteLine($"  {hit.SemanticSearch?.RerankerScore:F2}  {hit.Document["title"]}");
}
return 0;
