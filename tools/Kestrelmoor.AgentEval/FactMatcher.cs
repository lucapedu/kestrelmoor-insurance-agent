using System.Text.RegularExpressions;

namespace Kestrelmoor.AgentEval;

/// <summary>
/// Deterministic "must contain" check. Numbers are matched as WHOLE values: "500" must not be found
/// inside "£5,000" or "1500", but "£500" and "£500.00" count. Text facts use a plain contains.
/// Thousands separators and the pound sign are ignored, so "£1,048.32" matches "1048.32".
/// </summary>
public static partial class FactMatcher
{
    public static bool Contains(string answer, string fact)
    {
        var text = Normalise(answer);
        var expected = Normalise(fact).Trim();
        if (!NumberPattern().IsMatch(expected))
            return text.Contains(expected, StringComparison.OrdinalIgnoreCase);

        // Not preceded by a digit or a decimal point; optional ".0" / ".00"; not followed by more digits
        // or by a decimal part (so "500" doesn't match "500.50").
        var pattern = $@"(?<![\d.]){Regex.Escape(expected)}(?:\.0+)?(?!\d|\.\d)";
        return Regex.IsMatch(text, pattern);
    }

    private static string Normalise(string text) => text.Replace(",", "").Replace("£", "");

    [GeneratedRegex(@"^\d+(\.\d+)?$")]
    private static partial Regex NumberPattern();
}
