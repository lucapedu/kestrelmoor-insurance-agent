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
        // Easy Auth has already validated the token. Now check the caller's permission.
        // Local runs (func start) have no Easy Auth, so the check is skipped only in Development.
        if (!IsLocalDevelopment())
        {
            var auth = CallerAuthorization.Check(req.Headers[CallerAuthorization.HeaderName], AllowedCallers);
            if (!auth.IsAllowed)
            {
                logger.LogWarning("Quote request forbidden: {Reason}", auth.Reason);
                return new ObjectResult(new { errors = new[] { "Caller is not allowed to request quotes." } }) { StatusCode = StatusCodes.Status403Forbidden };
            }
            logger.LogInformation("Caller authorised by {Reason}", auth.Reason);
        }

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

    // Service principals allowed without the app role (app setting, set by infra/main.bicep).
    private static readonly IReadOnlySet<string> AllowedCallers =
        AllowList.Parse(Environment.GetEnvironmentVariable("Quotes__AllowedCallerObjectIds"));

    private static bool IsLocalDevelopment() =>
        string.Equals(Environment.GetEnvironmentVariable("AZURE_FUNCTIONS_ENVIRONMENT"), "Development", StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME"));
}
