using System.Text.Json;
using Kestrelmoor.Quotes.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Kestrelmoor.Quotes;

public sealed class GetQuote(IQuoteCalculator calculator, ILogger<GetQuote> logger)
{
    [Function("GetQuote")]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "quote")] HttpRequest req)
    {
        QuoteRequest? request;
        try
        {
            request = await req.ReadFromJsonAsync<QuoteRequest>();
        }
        catch (JsonException)
        {
            return new BadRequestObjectResult(new { errors = new[] { "Body must be JSON: { \"product\": \"home\", \"age\": 40, \"postcode\": \"CB1 2AB\" }" } });
        }

        if (request is null)
            return new BadRequestObjectResult(new { errors = new[] { "Request body is empty." } });

        var result = calculator.Calculate(request);
        if (!result.IsValid)
        {
            logger.LogInformation("Quote rejected: {Errors}", string.Join(" | ", result.Errors));
            return new BadRequestObjectResult(new { errors = result.Errors });
        }

        // No personal data in logs: product and premium only.
        logger.LogInformation("Quote {QuoteId} issued for {Product}: {Premium} GBP",
            result.Quote!.QuoteId, result.Quote.Product, result.Quote.AnnualPremium);

        return new OkObjectResult(result.Quote);
    }
}
