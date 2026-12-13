using System.Text.RegularExpressions;

namespace Kestrelmoor.AgentEval;

/// <summary>
/// Checks that each required amount is stated FOR the right policy, not just somewhere in the answer.
/// "Landlord £100, Renters £500" contains both numbers but has them swapped; this check fails it.
///
/// How: split the answer into sentences and lines; attribute each one to the first policy it names,
/// or, if it names none, to the policy of the previous sentence ("...on this policy is £500").
/// An amount passes if a sentence attributed to its policy contains it as a whole number.
/// </summary>
public static partial class PolicyAmountMatcher
{
    /// <returns>Missing pairs as "policy: amount"; empty when every pair is found.</returns>
    public static IReadOnlyList<string> Missing(string answer, IReadOnlyDictionary<string, string[]>? required)
    {
        if (required is null || required.Count == 0) return [];

        var byPolicy = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        string? current = null;
        foreach (var segment in Segments().Split(answer).Where(s => s.Trim().Length > 0))
        {
            var named = PolicyName().Match(segment);
            if (named.Success) current = Canonical(named.Value);
            if (current is null) continue;
            if (!byPolicy.TryGetValue(current, out var list)) byPolicy[current] = list = [];
            list.Add(segment);
        }

        var missing = new List<string>();
        foreach (var (policy, amounts) in required)
            foreach (var amount in amounts)
                if (!byPolicy.TryGetValue(Canonical(policy), out var segments) || !segments.Any(s => FactMatcher.Contains(s, amount)))
                    missing.Add($"{policy}: {amount}");
        return missing;
    }

    private static string Canonical(string name)
    {
        var n = name.ToLowerInvariant();
        return n.StartsWith("renter") ? "renters" : n;
    }

    // Sentence ends and line breaks (bullets). A decimal point like "£500.00" has no space after it, so it doesn't split.
    [GeneratedRegex(@"(?<=[.!?])\s+|\r?\n+")]
    private static partial Regex Segments();

    [GeneratedRegex(@"\b(renters?|landlord|gadget|home|motor|travel|pet|income protection)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PolicyName();
}
