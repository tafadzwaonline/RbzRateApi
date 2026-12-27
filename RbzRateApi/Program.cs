using RbzRateApi.Mcp;
using RbzRateApi.Middleware;
using RbzRateApi.Services;

var builder = WebApplication.CreateBuilder(args);

// ── Services ──────────────────────────────────────────────────────────────────

builder.Services.AddControllers();

// MCP server - exposes the service to AI clients at /mcp
builder.Services.AddMcpServer()
    .WithHttpTransport(o => o.Stateless = true)
    .WithTools<RateTools>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new()
    {
        Title       = "RBZ Exchange Rate API",
        Version     = "v1",
        Description = "Live USD/ZWG and other interbank rates scraped from the Reserve Bank of Zimbabwe."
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
            new List<string>()
        }
    });

    var xmlFile = $"{System.Reflection.Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath)) c.IncludeXmlComments(xmlPath);
});

// HttpClient for RBZ — 15-second timeout, polite request cadence
builder.Services.AddHttpClient<IRbzRateService, RbzRateService>(client =>
{
    client.BaseAddress = new Uri("https://www.rbz.co.zw/");
    client.Timeout     = TimeSpan.FromSeconds(15);
});

// CORS — open for development; restrict origins in production
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin()
              .AllowAnyHeader()
              .AllowAnyMethod());
});

// ── Build ─────────────────────────────────────────────────────────────────────

var app = builder.Build();

app.UsePathBase("/RbzApi");

app.UseMiddleware<ExceptionMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "RBZ Rate API v1"));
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
