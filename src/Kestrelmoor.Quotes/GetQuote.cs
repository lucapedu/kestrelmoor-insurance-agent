using System.Text.Json;
using Kestrelmoor.Quotes.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Kestrelmoor.Quotes;

public sealed class GetQuote(IQuoteCalculator calculator, ILogger<GetQuote> logger)
{
    /// <summary>
    /// For Copilot Studio and SPFx: invalid input is HTTP 400 with { errors }.
    /// </summary>
    [Function("GetQuote")]
    public Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "quote")] HttpRequest req) =>
        HandleAsync(req, validationErrorsAsOk: false);

    /// <summary>
    /// For the Foundry agent: invalid input is HTTP 200 with { quoted: false, errors }.
    /// Foundry's OpenAPI tool treats any non-2xx answer as a failed tool call and aborts the whole
    /// response (tool_user_error), so the model never sees "age 82 is outside 18-79" and can't
    /// explain it. A 200 hands the errors to the model as data. Same rules, same auth.
    /// </summary>
    [Function("GetQuoteForAgent")]
    public Task<IActionResult> RunForAgent(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "agent/quote")] HttpRequest req) =>
        HandleAsync(req, validationErrorsAsOk: true);

    private async Task<IActionResult> HandleAsync(HttpRequest req, bool validationErrorsAsOk)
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
            return Invalid(["Body must be JSON: { \"product\": \"home\", \"age\": 40, \"postcode\": \"CB1 2AB\" }"], validationErrorsAsOk);
        }

        if (request is null)
            return Invalid(["Request body is empty."], validationErrorsAsOk);

        var result = calculator.Calculate(request);
        if (!result.IsValid)
        {
            logger.LogInformation("Quote rejected: {Errors}", string.Join(" | ", result.Errors));
            return Invalid(result.Errors, validationErrorsAsOk);
        }

        // No personal data in logs: product and premium only.
        logger.LogInformation("Quote {QuoteId} issued for {Product}: {Premium} GBP",
            result.Quote!.QuoteId, result.Quote.Product, result.Quote.AnnualPremium);

        return new OkObjectResult(result.Quote);
    }

    private static IActionResult Invalid(IReadOnlyList<string> errors, bool asOk) =>
        asOk ? new OkObjectResult(new { quoted = false, errors })
             : new BadRequestObjectResult(new { errors });

    // Service principals allowed without the app role (app setting, set by infra/main.bicep).
    private static readonly IReadOnlySet<string> AllowedCallers =
        AllowList.Parse(Environment.GetEnvironmentVariable("Quotes__AllowedCallerObjectIds"));

    private static bool IsLocalDevelopment() =>
        string.Equals(Environment.GetEnvironmentVariable("AZURE_FUNCTIONS_ENVIRONMENT"), "Development", StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME"));
}
