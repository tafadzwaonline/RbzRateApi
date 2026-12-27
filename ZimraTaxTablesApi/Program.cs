using System;
using System.IO;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ZimraTaxTablesApi.Mcp;
using ZimraTaxTablesApi.Middleware;
using ZimraTaxTablesApi.Services;

var builder = WebApplication.CreateBuilder(args);

// ── Services ──────────────────────────────────────────────────────────────────

builder.Services.AddControllers();

// MCP server - exposes the service to AI clients at /mcp
builder.Services.AddMcpServer()
    .WithHttpTransport(o => o.Stateless = true)
    .WithTools<TaxTools>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new()
    {
        Title       = "ZIMRA PAYE Tax Tables API",
        Version     = "v1",
        Description = "API that fetches and parses the latest PAYE tax tables (USD and ZWG) from the Zimbabwe Revenue Authority website."
    });

    c.AddSecurityDefinition("ApiKey", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Description = "API Key authentication using the X-API-Key header. Example: 'dev-secret-key-12345'",
        In          = Microsoft.OpenApi.Models.ParameterLocation.Header,
        Name        = "X-API-Key",
        Type        = Microsoft.OpenApi.Models.SecuritySchemeType.ApiKey,
        Scheme      = "ApiKeyScheme"
    });

    c.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
    {
        {
            new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
                Reference = new Microsoft.OpenApi.Models.OpenApiReference
                {
                    Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme,
                    Id   = "ApiKey"
                },
                In = Microsoft.OpenApi.Models.ParameterLocation.Header
            },
            new System.Collections.Generic.List<string>()
        }
    });
});

// HttpClient for ZIMRA - 30-second timeout
builder.Services.AddHttpClient<IZimraScraperService, ZimraScraperService>(client =>
{
    client.BaseAddress = new Uri("https://www.zimra.co.zw/");
    client.Timeout     = TimeSpan.FromSeconds(30);
});

// CORS - open for development
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin()
              .AllowAnyHeader()
              .AllowAnyMethod());
});

// ── Build ─────────────────────────────────────────────────────────────────────

var app = builder.Build();

app.UsePathBase("/ZimraApi");

app.UseMiddleware<ExceptionMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "ZIMRA Tax Tables API v1"));
}

app.UseCors();

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseHttpsRedirection();
app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments("/mcp"),
    branch => branch.UseMiddleware<McpApiKeyMiddleware>());

app.MapControllers();
app.MapMcp("/mcp");

app.Run();
