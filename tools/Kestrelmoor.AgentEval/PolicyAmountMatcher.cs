using System.Text.RegularExpressions;

namespace Kestrelmoor.AgentEval;

/// <summary>
/// Checks that each required amount is stated FOR the right policy, not just somewhere in the answer.
/// "Landlord £100, Renters £500" contains both numbers but has them swapped; this check fails it.
///
/// How: split the answer into sentences and lines. Each amount belongs to the policy named closest
/// BEFORE it in the same sentence ("the landlord policy ... £500, while the renters policy ... £100").
/// If none is named before it, to the first policy named after it ("£500 applies under the landlord
/// policy"). If the sentence names no policy, to the last policy named in an earlier sentence
/// ("...on this policy is £500"). An amount passes if one of its occurrences belongs to its policy.
///
/// Limit: this is a heuristic over prose, not a parser. It catches swapped and misplaced amounts in
/// the usual answer shapes; the structured fix is a per-policy answer format, checked field by field.
/// </summary>
public static partial class PolicyAmountMatcher
{
    /// <returns>Missing pairs as "policy: amount"; empty when every pair is found.</returns>
    public static IReadOnlyList<string> Missing(string answer, IReadOnlyDictionary<string, string[]>? required)
    {
        if (required is null || required.Count == 0) return [];

        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? previous = null;
        foreach (var raw in Segments().Split(answer).Where(s => s.Trim().Length > 0))
        {
            // Same normalisation as FactMatcher: "£1,048.32" -> "1048.32".
            var segment = raw.Replace(",", "").Replace("£", "");
            var mentions = PolicyName().Matches(segment).Select(m => (m.Index, Policy: Canonical(m.Value))).ToList();

            foreach (var (policy, amounts) in required)
                foreach (var amount in amounts)
                    foreach (Match hit in Regex.Matches(segment, WholeNumber(amount)))
                    {
                        var owner = mentions.LastOrDefault(m => m.Index < hit.Index).Policy
                                    ?? mentions.FirstOrDefault(m => m.Index > hit.Index).Policy
                                    ?? previous;
                        if (owner == Canonical(policy)) found.Add($"{policy}: {amount}");
                    }

            if (mentions.Count > 0) previous = mentions[^1].Policy;
        }

        return required.SelectMany(r => r.Value.Select(a => $"{r.Key}: {a}"))
                       .Where(pair => !found.Contains(pair)).ToList();
    }

    // Same whole-number rule as FactMatcher: "500" matches "500" and "500.00", not "5000" or "1500".
    private static string WholeNumber(string amount) => $@"(?<![\d.]){Regex.Escape(amount.Trim())}(?:\.0+)?(?!\d|\.\d)";

    private static string Canonical(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.StartsWith("renter")) return "renters";
        if (n.StartsWith("home")) return "home";
        if (n.StartsWith("travel")) return "travel";
        return n;
    }

    // Sentence ends and line breaks (bullets). A decimal point like "£500.00" has no space after it, so it doesn't split.
    [GeneratedRegex(@"(?<=[.!?])\s+|\r?\n+")]
    private static partial Regex Segments();

    // "home" and "travel" only as policy names ("home insurance"), not "contents at home" or "while you travel".
    [GeneratedRegex(@"\b(renters?|landlord|gadget|home (?:insurance|policy|cover)|motor|travel (?:insurance|policy|cover)|pet|income protection)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PolicyName();
}
