using System.Security.Cryptography;
using System.Text;

namespace ZimraTaxTablesApi.Middleware;

/// <summary>
/// Requires the X-API-Key header on the MCP endpoint. The [ApiKey] attribute is an MVC
/// filter, so it only covers controllers.
/// </summary>
public sealed class McpApiKeyMiddleware(RequestDelegate next, IConfiguration configuration)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        var expected = configuration["Authentication:ApiKey"];
        if (string.IsNullOrWhiteSpace(expected))
        {
            ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await ctx.Response.WriteAsJsonAsync(new { error = "API Key authentication is not configured on the server." });
            return;
        }

        var provided = ctx.Request.Headers["X-API-Key"].ToString();
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(provided)))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await ctx.Response.WriteAsJsonAsync(new { error = "Missing or invalid API Key. Provide it in the 'X-API-Key' header." });
            return;
        }

        await next(ctx);
    }
}
