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
