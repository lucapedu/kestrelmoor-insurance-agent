// Evaluation gate for the Kestrelmoor Foundry twin.
//
//   dotnet run --project tools/Kestrelmoor.AgentEval -- [--agent-version 7] [--skip-tags quote] [--min-pass-rate 0.9]
//
// Asks the deployed agent the 20 questions in eval/foundry/eval-cases.json, scores each answer
// (deterministic checks + LLM judge) and exits with code 1 if the pass rate is under the gate,
// so GitHub Actions fails the run. Uses Entra ID only (az login locally, OIDC in Actions).

using Azure.AI.Projects;
using Azure.Identity;
using Kestrelmoor.AgentEval;
using Kestrelmoor.FoundryAgent;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;

string? Arg(string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();

var settings = AgentSettings.FromEnvironment();
var agentVersion = Arg("--agent-version");
var skipTags = (Arg("--skip-tags") ?? Environment.GetEnvironmentVariable("EVAL_SKIP_TAGS") ?? "")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var minPassRate = double.Parse(Arg("--min-pass-rate") ?? "0.9", System.Globalization.CultureInfo.InvariantCulture);
var judgeDeployment = Environment.GetEnvironmentVariable("EVAL_JUDGE_DEPLOYMENT") ?? settings.ModelDeployment;

var root = FindRepoRoot();
var reportPath = Arg("--report") ?? Path.Combine(root, "eval", "foundry", "results", "latest.md");
var cases = EvalCase.Load(Path.Combine(root, "eval", "foundry", "eval-cases.json"));
var skipped = cases.Where(c => skipTags.Any(c.HasTag)).ToList();
var toRun = cases.Except(skipped).ToList();

var credential = new DefaultAzureCredential(new DefaultAzureCredentialOptions { ExcludeInteractiveBrowserCredential = true });
var project = new AIProjectClient(settings.ProjectEndpoint, credential);
var runner = new AgentRunner(project, settings.AgentName, agentVersion);

// The judge is a model deployment in the same Foundry project, reached through the project's OpenAI client.
IChatClient judgeClient = project.ProjectOpenAIClient.GetChatClient(judgeDeployment).AsIChatClient();
var scorer = new Scorer(new ChatConfiguration(judgeClient), Scorer.LoadSections(Path.Combine(root, "data", "policies")), minJudgeScore: 3);

var agentLabel = agentVersion is null ? $"{settings.AgentName} (latest)" : $"{settings.AgentName} v{agentVersion}";
Console.WriteLine($"Evaluating {agentLabel}: {toRun.Count} cases, {skipped.Count} skipped, judge {judgeDeployment}.");

var results = new List<CaseResult>();
foreach (var c in toRun)
{
    var run = await runner.AskAsync(c.Question);
    var result = await scorer.ScoreAsync(c, run);
    results.Add(result);
    Console.ForegroundColor = result.Passed ? ConsoleColor.Green : ConsoleColor.Red;
    Console.Write($"  {c.Id,2} {(result.Passed ? "PASS" : "FAIL")}");
    Console.ResetColor();
    Console.WriteLine($"  {c.Category}  {result.Notes}");
}

var passRate = results.Count == 0 ? 0 : (double)results.Count(r => r.Passed) / results.Count;
var gatePassed = passRate >= minPassRate;
var report = Report.Build(results, skipped, agentLabel, passRate, minPassRate, gatePassed);

// Full path first: a bare file name such as "eval-report.md" has an empty directory name.
reportPath = Path.GetFullPath(reportPath);
Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
File.WriteAllText(reportPath, report);
if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } summary)
    File.AppendAllText(summary, report);

Console.WriteLine($"\n{(gatePassed ? "GATE PASSED" : "GATE FAILED")}: {results.Count(r => r.Passed)}/{results.Count} ({passRate:P0}), gate {minPassRate:P0}. Report: {reportPath}");
return gatePassed ? 0 : 1;

static string FindRepoRoot()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, "Kestrelmoor.slnx"))) return dir.FullName;
    return Directory.GetCurrentDirectory();
}
