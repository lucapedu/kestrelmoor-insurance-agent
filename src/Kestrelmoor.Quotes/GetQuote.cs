using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Kestrelmoor.Quotes;

public class GetQuote
{
    private readonly ILogger<GetQuote> _logger;

    public GetQuote(ILogger<GetQuote> logger)
    {
        _logger = logger;
    }

    [Function("GetQuote")]
    public IActionResult Run([HttpTrigger(AuthorizationLevel.Function, "get", "post")] HttpRequest req)
    {
        _logger.LogInformation("C# HTTP trigger function processed a request.");
        return new OkObjectResult("Welcome to Azure Functions!");
    }
}
