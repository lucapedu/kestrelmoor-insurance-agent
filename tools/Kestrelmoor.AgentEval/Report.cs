using System.Text;

namespace Kestrelmoor.AgentEval;

/// <summary>Markdown report: written to a file and, in GitHub Actions, to the job summary.</summary>
public static class Report
{
    public static string Build(IReadOnlyList<CaseResult> results, IReadOnlyList<EvalCase> skipped, string agent,
        double passRate, double minPassRate, bool gatePassed)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Foundry twin evaluation: {(gatePassed ? "PASSED" : "FAILED")}");
        sb.AppendLine();
        sb.AppendLine($"Agent `{agent}`, {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC. " +
                      $"Passed **{results.Count(r => r.Passed)}/{results.Count}** ({passRate:P0}); gate {minPassRate:P0}.");
        sb.AppendLine();
        sb.AppendLine($"Tool-call accuracy: {Ratio(results.Count(r => r.ToolOk), results.Count)}. " +
                      $"Mean equivalence {Mean(results.Select(r => r.Equivalence))}, relevance {Mean(results.Select(r => r.Relevance))}, " +
                      $"groundedness {Mean(results.Select(r => r.Groundedness))} (1-5, LLM judge).");
        if (skipped.Count > 0)
            sb.AppendLine($"\nSkipped by tag: {string.Join(", ", skipped.Select(c => c.Id))}.");
        sb.AppendLine();
        sb.AppendLine("| # | Category | Tools | Equiv. | Relev. | Ground. | Result | Notes |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var r in results)
            sb.AppendLine($"| {r.Case.Id} | {r.Case.Category} | {string.Join(", ", r.Run.ToolsCalled.Distinct())} | " +
                          $"{Num(r.Equivalence)} | {Num(r.Relevance)} | {Num(r.Groundedness)} | {(r.Passed ? "Pass" : "**Fail**")} | {r.Notes.Replace("|", "/")} |");

        // Failed answers in full, so a failure can be read (agent miss or judge miss?) without re-running.
        var failed = results.Where(r => !r.Passed && r.Run.Answer.Length > 0).ToList();
        if (failed.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Failed answers");
            foreach (var r in failed)
            {
                sb.AppendLine();
                sb.AppendLine($"**{r.Case.Id}. {r.Case.Question}**");
                sb.AppendLine();
                sb.AppendLine($"Expected: {r.Case.Expected}");
                sb.AppendLine();
                sb.AppendLine("Agent: " + r.Run.Answer.Replace("\n", " "));
            }
        }
        return sb.ToString();
    }

    private static string Num(double? v) => v is null ? "-" : v.Value.ToString("0.#");
    private static string Mean(IEnumerable<double?> values)
    {
        var list = values.Where(v => v is not null).Select(v => v!.Value).ToList();
        return list.Count == 0 ? "-" : list.Average().ToString("0.0");
    }
    private static string Ratio(int n, int d) => d == 0 ? "-" : $"{n}/{d}";
}
