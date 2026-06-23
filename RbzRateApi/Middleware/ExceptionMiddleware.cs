using System.Net;
using System.Text.Json;

namespace RbzRateApi.Middleware;

public sealed class ExceptionMiddleware
{
    private readonly RequestDelegate               _next;
    private readonly ILogger<ExceptionMiddleware>  _logger;

    public ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger)
    {
        _next   = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            await _next(ctx);
        }
        catch (TaskCanceledException)
        {
            // Client disconnected — swallow silently
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception");

            ctx.Response.StatusCode  = (int)HttpStatusCode.InternalServerError;
            ctx.Response.ContentType = "application/json";

            var body = JsonSerializer.Serialize(new
            {
                success = false,
                error   = "An unexpected error occurred.",
                detail  = ex.Message
            });

            await ctx.Response.WriteAsync(body);
        }
    }
}
