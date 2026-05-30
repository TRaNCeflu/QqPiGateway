using System.Text.Json.Serialization;

namespace QqPiGateway.QQ.Models;

/// <summary>
/// QQ Bot API WebSocket opcodes.
/// </summary>
public enum QqOpCode
{
    Dispatch = 0,
    Heartbeat = 1,
    Identify = 2,
    Resume = 6,
    Reconnect = 7,
    InvalidSession = 9,
    Hello = 10,
    HeartbeatAck = 11,
}

/// <summary>
/// Raw WebSocket event envelope from QQ Bot API.
/// </summary>
public record QqEvent
{
    [JsonPropertyName("op")]
    public int Op { get; init; }

    [JsonPropertyName("d")]
    public System.Text.Json.JsonElement? D { get; init; }

    [JsonPropertyName("s")]
    public uint? S { get; init; }

    [JsonPropertyName("t")]
    public string? T { get; init; }

    [JsonPropertyName("id")]
    public string? Id { get; init; }
}

/// <summary>
/// Parsed HELLO frame data (op 10).
/// </summary>
public record QqHelloData
{
    [JsonPropertyName("heartbeat_interval")]
    public int HeartbeatInterval { get; init; }
}

/// <summary>
/// Parsed READY event data.
/// </summary>
public record QqReadyData
{
    [JsonPropertyName("version")]
    public int Version { get; init; }

    [JsonPropertyName("session_id")]
    public required string SessionId { get; init; }

    [JsonPropertyName("user")]
    public required QqUserInfo User { get; init; }

    [JsonPropertyName("shard")]
    public int[]? Shard { get; init; }
}

/// <summary>
/// QQ user information.
/// </summary>
public record QqUserInfo
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("username")]
    public string? Username { get; init; }

    [JsonPropertyName("bot")]
    public bool Bot { get; init; }
}

/// <summary>
/// QQ message author information.
/// </summary>
public record QqMessageAuthor
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("username")]
    public string? Username { get; init; }
}

/// <summary>
/// Parsed message payload from C2C_MESSAGE_CREATE or GROUP_AT_MESSAGE_CREATE.
/// </summary>
public record QqMessagePayload
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("content")]
    public string? Content { get; init; }

    [JsonPropertyName("author")]
    public required QqMessageAuthor Author { get; init; }

    [JsonPropertyName("group_id")]
    public string? GroupId { get; init; }

    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; init; }

    [JsonPropertyName("timestamp")]
    public string? Timestamp { get; init; }

    [JsonPropertyName("mention_everyone")]
    public bool MentionEveryone { get; init; }
}

/// <summary>
/// Gateway bot response from /gateway/bot endpoint.
/// </summary>
public record QqGatewayData
{
    [JsonPropertyName("url")]
    public required string Url { get; init; }

    [JsonPropertyName("shards")]
    public int Shards { get; init; }

    [JsonPropertyName("session_start_limit")]
    public QqSessionStartLimit? SessionStartLimit { get; init; }
}

/// <summary>
/// Session start limit info from gateway response.
/// </summary>
public record QqSessionStartLimit
{
    [JsonPropertyName("total")]
    public int Total { get; init; }

    [JsonPropertyName("remaining")]
    public int Remaining { get; init; }

    [JsonPropertyName("reset_after")]
    public int ResetAfter { get; init; }

    [JsonPropertyName("max_concurrency")]
    public int MaxConcurrency { get; init; }
}
