namespace Kestrelmoor.Quotes.Models;

/// <summary>Request body for POST /api/quote.</summary>
public sealed record QuoteRequest(string? Product, int Age, string? Postcode);

/// <summary>A priced quote. Money is GBP, rounded to pence.</summary>
public sealed record QuoteResponse(
    string QuoteId,
    string Product,
    decimal AnnualPremium,
    decimal MonthlyPremium,
    decimal Excess,
    string Currency,
    DateOnly ValidUntil,
    IReadOnlyList<string> Notes);

/// <summary>Either a quote or a list of validation errors.</summary>
public sealed record QuoteResult(QuoteResponse? Quote, IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;

    public static QuoteResult Success(QuoteResponse quote) => new(quote, []);
    public static QuoteResult Invalid(IReadOnlyList<string> errors) => new(null, errors);
}
