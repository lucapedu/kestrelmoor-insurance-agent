using Kestrelmoor.Quotes;
using Kestrelmoor.Quotes.Models;

namespace Kestrelmoor.Quotes.Tests;

public class QuoteCalculatorTests
{
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly QuoteCalculator Calculator =
        new(new FixedTimeProvider(new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero)));

    [Fact]
    public void Home_in_Cambridge_is_base_price_plus_IPT()
    {
        var result = Calculator.Calculate(new QuoteRequest("home", 40, "CB1 2AB"));

        Assert.True(result.IsValid);
        Assert.Equal(268.80m, result.Quote!.AnnualPremium); // 240 x 1.12
        Assert.Equal(22.40m, result.Quote.MonthlyPremium);
        Assert.Equal(250m, result.Quote.Excess);
        Assert.Equal("GBP", result.Quote.Currency);
    }

    [Fact]
    public void Gadget_quote_states_both_excesses_from_the_policy()
    {
        // Policy: £75 for mobile phones, £50 for all other gadgets. One number can't hold both.
        var result = Calculator.Calculate(new QuoteRequest("gadget", 30, "CB1 2AB"));

        Assert.True(result.IsValid);
        Assert.Equal(75m, result.Quote!.Excess);
        Assert.Contains(result.Quote.Notes, n => n.Contains("£75 for mobile phones") && n.Contains("£50 for all other gadgets"));
    }

    [Fact]
    public void Only_gadget_quotes_carry_the_two_excess_note()
    {
        var result = Calculator.Calculate(new QuoteRequest("home", 40, "CB1 2AB"));
        Assert.DoesNotContain(result.Quote!.Notes, n => n.Contains("mobile phones"));
    }

    [Fact]
    public void Travel_uses_the_higher_IPT_rate()
    {
        var result = Calculator.Calculate(new QuoteRequest("travel", 30, "CB1 2AB"));

        Assert.Equal(102.00m, result.Quote!.AnnualPremium); // 85 x 1.20
    }

    [Fact]
    public void Young_driver_pays_more_and_has_a_600_excess()
    {
        var young = Calculator.Calculate(new QuoteRequest("motor", 22, "CB1 2AB")).Quote!;
        var adult = Calculator.Calculate(new QuoteRequest("motor", 40, "CB1 2AB")).Quote!;

        Assert.True(young.AnnualPremium > adult.AnnualPremium);
        Assert.Equal(600m, young.Excess);
        Assert.Equal(350m, adult.Excess);
    }

    [Fact]
    public void London_costs_more_than_Cambridge_for_home()
    {
        var london = Calculator.Calculate(new QuoteRequest("home", 40, "SW1A 1AA")).Quote!;
        var cambridge = Calculator.Calculate(new QuoteRequest("home", 40, "CB1 2AB")).Quote!;

        Assert.Equal(336.00m, london.AnnualPremium); // 240 x 1.25 x 1.12
        Assert.True(london.AnnualPremium > cambridge.AnnualPremium);
    }

    [Theory]
    [InlineData("travel", 80)]
    [InlineData("income-protection", 60)]
    [InlineData("home", 16)]
    public void Ages_outside_the_product_range_are_rejected(string product, int age)
    {
        var result = Calculator.Calculate(new QuoteRequest(product, age, "CB1 2AB"));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("ages"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("NOT A POSTCODE")]
    public void Invalid_postcodes_are_rejected(string postcode)
    {
        var result = Calculator.Calculate(new QuoteRequest("home", 40, postcode));

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Unknown_product_is_rejected_with_the_list_of_valid_ones()
    {
        var result = Calculator.Calculate(new QuoteRequest("boat", 40, "CB1 2AB"));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("motor"));
    }

    [Fact]
    public void Quote_is_valid_for_30_days()
    {
        var result = Calculator.Calculate(new QuoteRequest("pet", 40, "CB1 2AB"));

        Assert.Equal(new DateOnly(2027, 1, 16), result.Quote!.ValidUntil);
    }
}
