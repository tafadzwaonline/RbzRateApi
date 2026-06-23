using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using System;
using System.Threading.Tasks;

namespace ZimraTaxTablesApi.Attributes;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ApiKeyAttribute : Attribute, IAsyncActionFilter
{
    private const string ApiKeyHeaderName = "X-API-Key";

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var configuration = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var expectedApiKey = configuration.GetValue<string>("Authentication:ApiKey");

        if (string.IsNullOrWhiteSpace(expectedApiKey))
        {
            context.Result = new ObjectResult(new { error = "API Key authentication is not configured on the server." })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
            return;
        }

        if (!context.HttpContext.Request.Headers.TryGetValue(ApiKeyHeaderName, out var extractedApiKey))
        {
            context.Result = new ObjectResult(new { error = "API Key is missing. Please provide it in the 'X-API-Key' header." })
            {
                StatusCode = StatusCodes.Status401Unauthorized
            };
            return;
        }

        if (!string.Equals(expectedApiKey, extractedApiKey, StringComparison.Ordinal))
        {
            context.Result = new ObjectResult(new { error = "Invalid API Key." })
            {
                StatusCode = StatusCodes.Status401Unauthorized
            };
            return;
        }

        await next();
    }
}
