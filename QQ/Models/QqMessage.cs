using System.Text.Json.Serialization;

namespace QqPiGateway.QQ.Models;

/// <summary>
/// Request to send a text message to a user or group.
/// </summary>
public record QqSendMessageRequest
{
    [JsonPropertyName("content")]
    public required string Content { get; init; }

    [JsonPropertyName("msg_type")]
    public int MsgType { get; init; } = 0; // 0 = text

    [JsonPropertyName("msg_id")]
    public string? MsgId { get; init; }

    [JsonPropertyName("event_id")]
    public string? EventId { get; init; }

    [JsonPropertyName("msg_seq")]
    public uint? MsgSeq { get; init; }

    [JsonPropertyName("input_notify")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public QqInputNotify? InputNotify { get; init; }
}

/// <summary>
/// Typing indicator payload for msg_type=6.
/// Shows "对方正在输入..." in QQ.
/// </summary>
public record QqInputNotify
{
    [JsonPropertyName("input_type")]
    public int InputType { get; init; } = 1;

    [JsonPropertyName("input_second")]
    public int InputSecond { get; init; } = 60;
}

/// <summary>
/// Response from sending a message.
/// </summary>
public record QqSendMessageResponse
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("timestamp")]
    public string? Timestamp { get; init; }
}
