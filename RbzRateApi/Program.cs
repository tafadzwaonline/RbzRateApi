using RbzRateApi.Middleware;
using RbzRateApi.Services;

var builder = WebApplication.CreateBuilder(args);

// ── Services ──────────────────────────────────────────────────────────────────

builder.Services.AddControllers();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new()
    {
        Title       = "RBZ Exchange Rate API",
        Version     = "v1",
        Description = "Live USD/ZWG and other interbank rates scraped from the Reserve Bank of Zimbabwe."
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

app.UseMiddleware<ExceptionMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "RBZ Rate API v1"));
}

app.UseCors();
app.UseHttpsRedirection();
app.MapControllers();

app.Run();
