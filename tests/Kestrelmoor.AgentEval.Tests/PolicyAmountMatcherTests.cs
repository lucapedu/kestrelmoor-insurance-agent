using Kestrelmoor.AgentEval;

namespace Kestrelmoor.AgentEval.Tests;

public class PolicyAmountMatcherTests
{
    private static readonly Dictionary<string, string[]> Q10 = new()
    {
        ["landlord"] = ["500"],
        ["renters"] = ["100"],
    };

    [Fact]
    public void Correct_answer_with_each_excess_next_to_its_policy_passes()
    {
        const string answer =
            "- Landlord's carpet: Kestrelmoor Landlord Insurance covers landlord-owned carpets under its £10,000 contents limit, with a £500 escape-of-water excess.\n" +
            "- Your sofa: The Landlord policy excludes your belongings. If you have Kestrelmoor Renters Contents Insurance, it covers home contents up to £30,000, with a £100 excess per claim.";
        Assert.Empty(PolicyAmountMatcher.Missing(answer, Q10));
    }

    [Fact]
    public void Amount_in_a_follow_on_sentence_counts_for_the_policy_named_before_it()
    {
        const string answer =
            "The Kestrelmoor Landlord policy covers the carpet up to £10,000. The excess for escape of water claims on this policy is £500. " +
            "Your Renters Contents insurance covers the sofa. The excess is £100 for every claim.";
        Assert.Empty(PolicyAmountMatcher.Missing(answer, Q10));
    }

    [Fact]
    public void Swapped_amounts_fail_even_though_both_numbers_appear()
    {
        // Found in review: the whole-number check alone accepted this.
        const string answer = "The Landlord policy excess is £100. The Renters Contents excess is £500.";
        Assert.Equal(["landlord: 500", "renters: 100"], PolicyAmountMatcher.Missing(answer, Q10));
    }

    [Fact]
    public void Missing_renters_excess_fails()
    {
        const string answer =
            "The Landlord policy covers the carpet with a £500 escape of water excess. " +
            "Your sofa would be covered by Renters Contents insurance up to £30,000; the excess is not specified here.";
        Assert.Equal(["renters: 100"], PolicyAmountMatcher.Missing(answer, Q10));
    }

    [Fact]
    public void Q7_phone_excess_must_belong_to_the_gadget_policy()
    {
        var q7 = new Dictionary<string, string[]> { ["gadget"] = ["75"] };
        Assert.Empty(PolicyAmountMatcher.Missing(
            "Renters: no, mobile phones are excluded at home and away. Gadget: yes, a cracked screen is covered, with a £75 excess for phones.", q7));
        Assert.Equal(["gadget: 75"], PolicyAmountMatcher.Missing(
            "Gadget: yes, a cracked screen is covered. Renters has a £75 excess.", q7));
    }

    [Fact]
    public void Two_policies_in_one_sentence_each_keep_their_own_amount()
    {
        // Found in review 5: the first-policy-per-sentence rule failed this correct answer.
        const string answer =
            "The landlord's policy covers the carpet with a £500 excess, while the renters policy covers the sofa with a £100 excess.";
        Assert.Empty(PolicyAmountMatcher.Missing(answer, Q10));
    }

    [Fact]
    public void Comparison_with_the_wrong_policy_named_first_fails()
    {
        // Found in review 5: the first-policy-per-sentence rule passed these swapped amounts.
        const string answer =
            "Unlike the landlord policy, the renters policy has a £500 excess. Unlike the renters policy, the landlord policy has a £100 excess.";
        Assert.Equal(["landlord: 500", "renters: 100"], PolicyAmountMatcher.Missing(answer, Q10));
    }

    [Fact]
    public void Amount_before_the_policy_name_belongs_to_that_policy()
    {
        const string answer = "A £500 excess applies under the landlord policy. Renters Contents insurance has a £100 excess.";
        Assert.Empty(PolicyAmountMatcher.Missing(answer, Q10));
    }

    [Fact]
    public void No_requirements_means_nothing_missing() =>
        Assert.Empty(PolicyAmountMatcher.Missing("anything", null));
}
