using System.Text.RegularExpressions;
using Kestrelmoor.Quotes.Models;

namespace Kestrelmoor.Quotes;

public interface IQuoteCalculator
{
    QuoteResult Calculate(QuoteRequest request);
}

/// <summary>
/// Prices the eight fictional Kestrelmoor products. Pure logic, no I/O,
/// so it is fully unit-testable. TimeProvider is injected so tests can fix "today".
/// </summary>
public sealed partial class QuoteCalculator(TimeProvider timeProvider) : IQuoteCalculator
{
    private const decimal StandardIpt = 0.12m; // UK Insurance Premium Tax, standard rate
    private const decimal HigherIpt = 0.20m;   // higher rate, applies to travel insurance
    private const int QuoteValidDays = 30;

    private sealed record Product(string Name, decimal BasePremium, decimal Excess, int MinAge, int MaxAge, decimal IptRate);

    private static readonly Dictionary<string, Product> Products = new(StringComparer.OrdinalIgnoreCase)
    {
        ["home"]              = new("Home",              240m, 250m, 18, 100, StandardIpt),
        ["motor"]             = new("Motor",             520m, 350m, 17, 85,  StandardIpt),
        ["travel"]            = new("Travel",             85m, 100m, 18, 79,  HigherIpt),
        ["pet"]               = new("Pet",               180m,  99m, 18, 100, StandardIpt),
        ["landlord"]          = new("Landlord",          310m, 300m, 18, 100, StandardIpt),
        ["renters"]           = new("Renters contents",   95m, 100m, 18, 100, StandardIpt),
        ["gadget"]            = new("Gadget",             72m,  75m, 18, 100, StandardIpt),
        ["income-protection"] = new("Income protection", 360m,   0m, 18, 59,  StandardIpt),
    };

    private static readonly HashSet<string> LondonAreas = new(StringComparer.OrdinalIgnoreCase)
        { "E", "EC", "N", "NW", "SE", "SW", "W", "WC" };

    private static readonly HashSet<string> BigCityAreas = new(StringComparer.OrdinalIgnoreCase)
        { "B", "M", "L", "G", "LS" };

    [GeneratedRegex(@"^([A-Z]{1,2})[0-9][A-Z0-9]?\s*[0-9][A-Z]{2}$", RegexOptions.IgnoreCase)]
    private static partial Regex UkPostcode();

    public QuoteResult Calculate(QuoteRequest request)
    {
        var errors = new List<string>();

        Product? product = null;
        if (string.IsNullOrWhiteSpace(request.Product) || !Products.TryGetValue(request.Product.Trim(), out product))
            errors.Add($"Unknown product. Use one of: {string.Join(", ", Products.Keys)}.");

        var postcode = request.Postcode?.Trim() ?? "";
        var match = UkPostcode().Match(postcode);
        if (!match.Success)
            errors.Add("Postcode must be a valid UK postcode, for example CB1 2AB.");

        if (product is not null && (request.Age < product.MinAge || request.Age > product.MaxAge))
            errors.Add($"{product.Name} cover is available for ages {product.MinAge} to {product.MaxAge}.");

        if (errors.Count > 0 || product is null)
            return QuoteResult.Invalid(errors);

        var notes = new List<string>();
        var area = match.Groups[1].Value.ToUpperInvariant();

        var premium = product.BasePremium
                      * AgeFactor(product, request.Age, notes)
                      * AreaFactor(product, area, notes);
        premium *= 1 + product.IptRate;

        var excess = product.Excess;
        if (product.Name == "Motor" && request.Age < 25)
        {
            excess += 250m;
            notes.Add("Excess includes a £250 young-driver addition (under 25).");
        }
        if (product.Name == "Gadget")
        {
            // The Gadget policy has two excesses. "excess" holds the mobile phone figure (the highest);
            // the note states both, so no channel shows £75 for a laptop without saying why.
            notes.Add("Excess per claim: £75 for mobile phones, £50 for all other gadgets (laptops, tablets and others).");
        }

        notes.Add($"Includes Insurance Premium Tax at {product.IptRate * 100:0}%.");

        var annual = Math.Round(premium, 2, MidpointRounding.AwayFromZero);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        return QuoteResult.Success(new QuoteResponse(
            QuoteId: $"KM-{product.Name[..3].ToUpperInvariant()}-{Guid.NewGuid():N}"[..20],
            Product: product.Name,
            AnnualPremium: annual,
            MonthlyPremium: Math.Round(annual / 12, 2, MidpointRounding.AwayFromZero),
            Excess: excess,
            Currency: "GBP",
            ValidUntil: today.AddDays(QuoteValidDays),
            Notes: notes));
    }

    private static decimal AgeFactor(Product product, int age, List<string> notes)
    {
        switch (product.Name)
        {
            case "Motor" when age < 25:
                notes.Add("Young driver loading applied.");
                return 1.8m;
            case "Motor" when age < 30:
                return 1.3m;
            case "Motor" when age >= 70:
                return 1.25m;
            case "Travel" when age >= 65:
                notes.Add("Travellers aged 65 to 79 pay a higher premium.");
                return 1.6m;
            case "Income protection":
                return 1m + (age - 18) * 0.03m;
            default:
                return 1m;
        }
    }

    private static decimal AreaFactor(Product product, string area, List<string> notes)
    {
        // Area only affects products tied to an address or a car.
        if (product.Name is "Travel" or "Income protection" or "Gadget")
            return 1m;

        if (LondonAreas.Contains(area))
        {
            notes.Add("London postcode loading applied.");
            return 1.25m;
        }

        return BigCityAreas.Contains(area) ? 1.15m : 1m;
    }
}
