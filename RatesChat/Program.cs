using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using RatesChat;

const int MaxTurns = 20;
const int MaxTextLength = 4000;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ChatSettings>(builder.Configuration.GetSection("Chat"));

builder.Services.AddChatClient(sp =>
    {
        var settings = sp.GetRequiredService<IOptions<ChatSettings>>().Value;
        // Loading the model and running it on a laptop can take minutes
        var http = new HttpClient { BaseAddress = new Uri(settings.OllamaUrl), Timeout = TimeSpan.FromMinutes(5) };
        return new OllamaApiClient(http, settings.Model);
    })
    .UseFunctionInvocation(configure: c => c.MaximumIterationsPerRequest = 6);

builder.Services.AddScoped<ChatService>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

// Streams the reply as one JSON object per line
app.MapPost("/api/chat", async (ChatRequest request, ChatService chat, IOptions<ChatSettings> settings,
    ILogger<Program> logger, HttpContext ctx) =>
{
    var turns = request.Messages;
    if (turns is not { Count: > 0 and <= MaxTurns } || turns[^1].Role != "user"
        || turns.Any(t => t.Role is not ("user" or "assistant") || string.IsNullOrWhiteSpace(t.Text) || t.Text.Length > MaxTextLength))
    {
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        await ctx.Response.WriteAsJsonAsync(new { error = $"Send 1 to {MaxTurns} messages of up to {MaxTextLength} characters, ending with a user message." });
        return;
    }

    ctx.Response.ContentType = "application/x-ndjson";
    ctx.Response.Headers.CacheControl = "no-store";

    async Task SendAsync(ChatEvent e)
    {
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(e, JsonSerializerOptions.Web) + "\n", ctx.RequestAborted);
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
    }

    try
    {
        await foreach (var e in chat.StreamAsync(turns, ctx.RequestAborted)) await SendAsync(e);
    }
    catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
    {
        // Browser closed or the user pressed Stop
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Chat failed");
        await SendAsync(new ChatEvent("error",
            $"The local model did not answer. Check that Ollama is running and that the model is installed: ollama pull {settings.Value.Model}"));
    }
});

app.Run();
