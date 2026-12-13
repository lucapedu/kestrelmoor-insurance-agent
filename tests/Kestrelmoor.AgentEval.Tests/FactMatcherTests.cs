using Kestrelmoor.AgentEval;

namespace Kestrelmoor.AgentEval.Tests;

public class FactMatcherTests
{
    [Fact]
    public void Q10_regression_500_is_not_found_inside_5000()
    {
        // Found in review: this answer omits the £500 landlord excess, but "5000" contains "500".
        const string answer = "Your renters tenant's liability covers up to £5,000, with a £100 excess.";
        Assert.False(FactMatcher.Contains(answer, "500"));
        Assert.True(FactMatcher.Contains(answer, "100"));
        Assert.True(FactMatcher.Contains(answer, "5000"));
    }

    [Theory]
    [InlineData("The escape of water excess is £500.", "500")]
    [InlineData("An excess of £500.00 applies.", "500")]
    [InlineData("Annual premium £1,048.32 (£87.36 a month).", "1048.32")]
    [InlineData("You pay £679.20 in total.", "679.20")]
    [InlineData("Up to £2,500 a month.", "2500")]
    [InlineData("Each trip can last up to 31 days.", "31")]
    public void Whole_values_match_with_currency_and_separators(string answer, string fact) =>
        Assert.True(FactMatcher.Contains(answer, fact));

    [Theory]
    [InlineData("The excess is £1500.", "500")]
    [InlineData("The excess is £500.50.", "500")]
    [InlineData("Premium £1,048.32.", "48.32")]
    [InlineData("Claims within 190 days.", "90")]
    public void Partial_numbers_do_not_match(string answer, string fact) =>
        Assert.False(FactMatcher.Contains(answer, fact));

    [Fact]
    public void Text_facts_use_case_insensitive_contains() =>
        Assert.True(FactMatcher.Contains("Call the Claims Line on 0800 000 0000.", "claims line"));
}
