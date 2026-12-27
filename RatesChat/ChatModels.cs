namespace RatesChat;

public sealed class ChatSettings
{
    public string OllamaUrl { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "qwen3:4b-instruct";
    public List<McpServerSettings> McpServers { get; set; } = [];
}

public sealed class McpServerSettings
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
}

public sealed record ChatTurn(string Role, string Text);

public sealed record ChatRequest(List<ChatTurn> Messages);

/// <summary>One line of the streamed reply. Type is text, tool_call, tool_result, notice or error.</summary>
public sealed record ChatEvent(
    string Type, string? Text = null, string? Id = null, string? Server = null, string? Tool = null, string? Data = null);
