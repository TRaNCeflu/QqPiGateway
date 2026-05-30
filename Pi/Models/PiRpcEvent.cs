using System.Text.Json.Serialization;

namespace QqPiGateway.Pi.Models;

/// <summary>
/// Event type strings for pi RPC events.
/// </summary>
public static class PiRpcEventTypes
{
    public const string AgentStart = "agent_start";
    public const string AgentEnd = "agent_end";
    public const string TurnStart = "turn_start";
    public const string TurnEnd = "turn_end";
    public const string MessageStart = "message_start";
    public const string MessageUpdate = "message_update";
    public const string MessageEnd = "message_end";
    public const string Error = "error";
}

/// <summary>
/// Raw RPC event received from pi subprocess via stdout.
/// </summary>
public record PiRpcEvent
{
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("message")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public System.Text.Json.JsonElement? Message { get; init; }

    [JsonPropertyName("assistantMessageEvent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PiRpcAssistantEvent? AssistantMessageEvent { get; init; }

    [JsonPropertyName("generatedMessages")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public System.Text.Json.JsonElement? GeneratedMessages { get; init; }

    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public System.Text.Json.JsonElement? Error { get; init; }

    /// <summary>Whether this is a text_delta assistant event.</summary>
    public bool IsTextDelta =>
        Type == PiRpcEventTypes.MessageUpdate
        && AssistantMessageEvent?.Type == "text_delta"
        && AssistantMessageEvent.Delta is not null;
}

/// <summary>
/// Message metadata within an RPC event.
/// </summary>
public record PiRpcMessage
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("role")]
    public string? Role { get; init; }
}

/// <summary>
/// Streaming assistant event within a message_update.
/// </summary>
public record PiRpcAssistantEvent
{
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("delta")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Delta { get; init; }

    [JsonPropertyName("contentIndex")]
    public int ContentIndex { get; init; }
}

/// <summary>
/// Error information from pi RPC error event.
/// </summary>
public record PiRpcErrorInfo
{
    [JsonPropertyName("message")]
    public string? Message { get; init; }

    [JsonPropertyName("code")]
    public string? Code { get; init; }
}

/// <summary>
/// Aggregated response from pi RPC, collected from streaming text_delta events.
/// </summary>
public record PiRpcResponse
{
    /// <summary>Full aggregated text from all text_delta events.</summary>
    public required string Text { get; init; }

    /// <summary>Number of text_delta chunks received.</summary>
    public int ChunkCount { get; init; }

    /// <summary>Duration of the RPC call.</summary>
    public TimeSpan Duration { get; init; }

    /// <summary>Whether the response was aborted due to timeout.</summary>
    public bool TimedOut { get; init; }
}
