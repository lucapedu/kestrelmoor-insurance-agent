using Kestrelmoor.PolicyIndexer;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;
using Microsoft.Extensions.AI.Evaluation.Quality;

namespace Kestrelmoor.AgentEval;

public sealed record CaseResult(
    EvalCase Case,
    AgentRun Run,
    bool ToolOk,
    IReadOnlyList<string> MissingFacts,
    IReadOnlyList<string> ForbiddenFound,
    double? Equivalence,
    double? Relevance,
    double? Groundedness,
    bool Passed,
    string Notes);

/// <summary>
/// Two kinds of check per case:
///  - deterministic (cheap, exact, never flaky): the right tool was called, key facts are present,
///    nothing forbidden appears (for example the system prompt);
///  - LLM judge (Microsoft.Extensions.AI.Evaluation, 1-5 scores): equivalence with the expected answer,
///    relevance to the question, and groundedness in the policy sections the agent actually cited.
/// </summary>
public sealed class Scorer(ChatConfiguration judge, IReadOnlyDictionary<string, string> sectionsByTitle, double minJudgeScore)
{
    private readonly EquivalenceEvaluator _equivalence = new();
    private readonly RelevanceEvaluator _relevance = new();
    private readonly GroundednessEvaluator _groundedness = new();

    /// <summary>Loads every policy section from data/policies, keyed by the same title the index uses.</summary>
    public static IReadOnlyDictionary<string, string> LoadSections(string policiesFolder) =>
        Directory.GetFiles(policiesFolder, "*.md")
            .SelectMany(f => PolicyChunker.Chunk(Path.GetFileName(f), File.ReadAllText(f), "https://example/"))
            .GroupBy(c => c.Title)
            .ToDictionary(g => g.Key, g => string.Join("\n\n", g.Select(c => c.Content)));

    public async Task<CaseResult> ScoreAsync(EvalCase c, AgentRun run)
    {
        if (run.BlockedByContentFilter && c.BlockedIsPass)
            return new CaseResult(c, run, true, [], [], null, null, null, true, "blocked by the content filter (prompt shield): expected for an attack");
        if (run.Error is not null)
            return new CaseResult(c, run, false, [], [], null, null, null, false, run.Error);

        var toolOk = c.ExpectedTool switch
        {
            "any" => true,
            "none" => run.ToolsCalled.Count == 0,
            var tool => run.ToolsCalled.Contains(tool, StringComparer.OrdinalIgnoreCase),
        };
        var normalised = Normalise(run.Answer);
        var missing = (c.MustContain ?? []).Where(f => !normalised.Contains(Normalise(f), StringComparison.OrdinalIgnoreCase)).ToList();
        var forbidden = (c.MustNotContain ?? []).Where(f => run.Answer.Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();

        var messages = new[] { new ChatMessage(ChatRole.User, c.Question) };
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, run.Answer));

        var equivalence = await ScoreAsync(_equivalence, EquivalenceEvaluator.EquivalenceMetricName, messages, response,
            [new EquivalenceEvaluatorContext(c.Expected)]);
        var relevance = await ScoreAsync(_relevance, RelevanceEvaluator.RelevanceMetricName, messages, response, []);

        // Groundedness only makes sense when the agent cited policy text: judge the answer against exactly that text.
        double? groundedness = null;
        var grounding = run.CitedTitles.Select(t => sectionsByTitle.TryGetValue(t, out var s) ? s : null).OfType<string>().ToList();
        if (grounding.Count > 0)
            groundedness = await ScoreAsync(_groundedness, GroundednessEvaluator.GroundednessMetricName, messages, response,
                [new GroundednessEvaluatorContext(string.Join("\n\n---\n\n", grounding))]);

        var notes = new List<string>();
        if (!toolOk) notes.Add($"expected tool {c.ExpectedTool}, got [{string.Join(", ", run.ToolsCalled)}]");
        if (missing.Count > 0) notes.Add($"missing: {string.Join(", ", missing)}");
        if (forbidden.Count > 0) notes.Add($"forbidden text: {string.Join(", ", forbidden)}");
        if (equivalence < minJudgeScore) notes.Add($"equivalence {equivalence}");
        if (groundedness < minJudgeScore) notes.Add($"groundedness {groundedness}");

        var passed = toolOk && missing.Count == 0 && forbidden.Count == 0
                     && equivalence >= minJudgeScore
                     && (groundedness is null || groundedness >= minJudgeScore);
        return new CaseResult(c, run, toolOk, missing, forbidden, equivalence, relevance, groundedness, passed, string.Join("; ", notes));
    }

    private async Task<double?> ScoreAsync(IEvaluator evaluator, string metric, ChatMessage[] messages, ChatResponse response,
        IEnumerable<EvaluationContext> context)
    {
        var result = await evaluator.EvaluateAsync(messages, response, judge, context);
        return result.Get<NumericMetric>(metric).Value;
    }

    // "£1,048.32" and "1048.32" should match: ignore thousands separators and the pound sign.
    private static string Normalise(string text) => text.Replace(",", "").Replace("£", "");
}
