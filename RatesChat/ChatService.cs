using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;

namespace RatesChat;

/// <summary>Connects to the MCP servers, offers their tools to the local model and streams the reply.</summary>
public sealed class ChatService(IChatClient model, IOptions<ChatSettings> settings, ILogger<ChatService> logger)
{
    private const string SystemPrompt = """
        You answer questions about Zimbabwean exchange rates and PAYE income tax.
        - Get every rate, tax band and calculation from the tools. Never use remembered figures and never do arithmetic yourself.
        - Tax and currency conversion are different tools. To convert a tax result, first call calculate_paye, then call convert_currency with the totalPaye it returned.
        - If the pay period is not given, use Monthly. If the currency of an income is not given, ask.
        - State the rate date or tax year behind each figure. If isOfficial or isLive is false, say the figures are backup estimates.
        - If a tool fails or is missing, say you cannot get that figure.
        - If the question is about something else, say what you can help with.
        - Reply in short plain sentences without Markdown.
        """;

    public async IAsyncEnumerable<ChatEvent> StreamAsync(
        List<ChatTurn> turns, [EnumeratorCancellation] CancellationToken ct)
    {
        // Connect per request: it is cheap on localhost and copes with an API restarting.
        var connections = await Task.WhenAll(settings.Value.McpServers.Select(s => ConnectAsync(s, ct)));
        try
        {
            var tools = new List<AITool>();
            var serverByTool = new Dictionary<string, string>();

            foreach (var (server, client, serverTools) in connections)
            {
                if (client is null)
                {
                    yield return new ChatEvent("notice", $"The {server.Name} server is not reachable at {server.Url}, so its figures are unavailable.");
                    continue;
                }

                foreach (var tool in serverTools)
                {
                    tools.Add(tool);
                    serverByTool[tool.Name] = server.Name;
                }
            }

            var messages = new List<ChatMessage> { new(ChatRole.System, SystemPrompt) };
            messages.AddRange(turns.Select(t => new ChatMessage(t.Role == "user" ? ChatRole.User : ChatRole.Assistant, t.Text)));

            var options = new ChatOptions { Tools = tools, Temperature = 0 };
            options.AdditionalProperties = new() { ["num_ctx"] = 8192 };

            await foreach (var update in model.GetStreamingResponseAsync(messages, options, ct))
            {
                foreach (var content in update.Contents)
                {
                    switch (content)
                    {
                        case TextContent { Text.Length: > 0 } text:
                            yield return new ChatEvent("text", text.Text);
                            break;
                        case FunctionCallContent call:
                            yield return new ChatEvent("tool_call", Id: call.CallId, Tool: call.Name,
                                Server: serverByTool.GetValueOrDefault(call.Name),
                                Data: JsonSerializer.Serialize(call.Arguments, AIJsonUtilities.DefaultOptions));
                            break;
                        case FunctionResultContent result:
                            yield return new ChatEvent("tool_result", Id: result.CallId, Data: ResultText(result));
                            break;
                    }
                }
            }
        }
        finally
        {
            foreach (var (_, client, _) in connections)
            {
                if (client is not null) await client.DisposeAsync();
            }
        }
    }

    private async Task<(McpServerSettings Server, McpClient? Client, IList<McpClientTool> Tools)> ConnectAsync(
        McpServerSettings server, CancellationToken ct)
    {
        McpClient? client = null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));

            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Name = server.Name,
                Endpoint = new Uri(server.Url),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["X-API-Key"] = server.ApiKey }
            });

            client = await McpClient.CreateAsync(transport, cancellationToken: timeout.Token);
            return (server, client, await client.ListToolsAsync(cancellationToken: timeout.Token));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not connect to MCP server {Server} at {Url}", server.Name, server.Url);
            if (client is not null) await client.DisposeAsync();
            return (server, null, []);
        }
    }

    private static string ResultText(FunctionResultContent result) => result.Result switch
    {
        null => result.Exception?.Message ?? string.Empty,
        string s => s,
        TextContent t => t.Text,
        IEnumerable<AIContent> many => string.Join("\n", many.OfType<TextContent>().Select(t => t.Text)),
        // A failed MCP call comes back as the raw result object
        JsonElement { ValueKind: JsonValueKind.Object } e when e.TryGetProperty("content", out var c)
            && c.ValueKind == JsonValueKind.Array =>
            string.Join("\n", c.EnumerateArray().Select(i => i.TryGetProperty("text", out var t) ? t.GetString() : null)),
        var other => JsonSerializer.Serialize(other, AIJsonUtilities.DefaultOptions)
    };
}
