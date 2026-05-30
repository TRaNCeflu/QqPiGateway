using System.Text.Json;
using QqPiGateway.QQ;
using QqPiGateway.QQ.Models;
using Xunit;

namespace QqPiGateway.Tests;

/// <summary>
/// Tests for QQ Bot API DTO serialization and deserialization.
/// </summary>
public class QqDtoTests
{
    [Fact]
    public void Deserialize_QqEvent_DispatchFrame_ShouldParseCorrectly()
    {
        // Arrange
        var json = """
        {
            "op": 0,
            "s": 42,
            "t": "C2C_MESSAGE_CREATE",
            "id": "event_123",
            "d": {
                "id": "msg_456",
                "content": "Hello bot!",
                "author": { "id": "user_789", "username": "TestUser" },
                "group_id": "",
                "channel_id": ""
            }
        }
        """;

        // Act
        var evt = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqEvent);

        // Assert
        Assert.NotNull(evt);
        Assert.Equal(0, evt.Op);
        Assert.Equal(42u, evt.S);
        Assert.Equal("C2C_MESSAGE_CREATE", evt.T);
        Assert.Equal("event_123", evt.Id);
        Assert.NotNull(evt.D);
    }

    [Fact]
    public void Deserialize_QqEvent_HelloFrame_ShouldParseCorrectly()
    {
        // Arrange
        var json = """
        {
            "op": 10,
            "d": {
                "heartbeat_interval": 30000
            }
        }
        """;

        // Act
        var evt = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqEvent);
        var hello = JsonSerializer.Deserialize(
            evt!.D?.GetRawText() ?? "{}",
            QqJsonContext.Default.QqHelloData);

        // Assert
        Assert.NotNull(evt);
        Assert.Equal(10, evt.Op);
        Assert.NotNull(hello);
        Assert.Equal(30000, hello.HeartbeatInterval);
    }

    [Fact]
    public void Deserialize_QqMessagePayload_C2CMessage_ShouldParseCorrectly()
    {
        // Arrange
        var json = """
        {
            "id": "msg_001",
            "content": "Hello, how are you?",
            "author": { "id": "user_001", "username": "Alice" },
            "group_id": "",
            "channel_id": "",
            "timestamp": "2026-05-30T10:00:00+08:00"
        }
        """;

        // Act
        var payload = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqMessagePayload);

        // Assert
        Assert.NotNull(payload);
        Assert.Equal("msg_001", payload.Id);
        Assert.Equal("Hello, how are you?", payload.Content);
        Assert.NotNull(payload.Author);
        Assert.Equal("user_001", payload.Author.Id);
        Assert.Equal("Alice", payload.Author.Username);
        Assert.Equal("", payload.GroupId);
        Assert.False(payload.MentionEveryone);
    }

    [Fact]
    public void Deserialize_QqMessagePayload_GroupAtMessage_ShouldParseCorrectly()
    {
        // Arrange
        var json = """
        {
            "id": "msg_002",
            "content": "@bot hello everyone",
            "author": { "id": "user_002", "username": "Bob" },
            "group_id": "group_abc",
            "channel_id": "channel_xyz",
            "timestamp": "2026-05-30T10:05:00+08:00",
            "mention_everyone": false
        }
        """;

        // Act
        var payload = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqMessagePayload);

        // Assert
        Assert.NotNull(payload);
        Assert.Equal("msg_002", payload.Id);
        Assert.Equal("group_abc", payload.GroupId);
        Assert.Equal("channel_xyz", payload.ChannelId);
        Assert.Equal("user_002", payload.Author.Id);
        Assert.Equal("Bob", payload.Author.Username);
        Assert.False(payload.MentionEveryone);
    }

    [Fact]
    public void Deserialize_QqGatewayData_ShouldParseCorrectly()
    {
        // Arrange
        var json = """
        {
            "url": "wss://api.sgroup.qq.com/websocket/",
            "shards": 1,
            "session_start_limit": {
                "total": 1000,
                "remaining": 999,
                "reset_after": 86400000,
                "max_concurrency": 1
            }
        }
        """;

        // Act
        var gateway = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqGatewayData);

        // Assert
        Assert.NotNull(gateway);
        Assert.Equal("wss://api.sgroup.qq.com/websocket/", gateway.Url);
        Assert.Equal(1, gateway.Shards);
        Assert.NotNull(gateway.SessionStartLimit);
        Assert.Equal(1000, gateway.SessionStartLimit.Total);
        Assert.Equal(1, gateway.SessionStartLimit.MaxConcurrency);
    }

    [Fact]
    public void Deserialize_QqEventWithReadyData_ShouldParseCorrectly()
    {
        // Arrange
        var json = """
        {
            "op": 0,
            "s": 1,
            "t": "READY",
            "d": {
                "version": 1,
                "session_id": "session_abc123",
                "user": { "id": "bot_001", "username": "MyBot", "bot": true },
                "shard": [0, 1]
            }
        }
        """;

        // Act
        var evt = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqEvent);
        var ready = JsonSerializer.Deserialize(
            evt!.D?.GetRawText() ?? "{}",
            QqJsonContext.Default.QqReadyData);

        // Assert
        Assert.NotNull(evt);
        Assert.Equal(0, evt.Op);
        Assert.Equal("READY", evt.T);
        Assert.Equal(1u, evt.S);

        Assert.NotNull(ready);
        Assert.Equal("session_abc123", ready.SessionId);
        Assert.Equal(1, ready.Version);
        Assert.NotNull(ready.User);
        Assert.Equal("bot_001", ready.User.Id);
        Assert.Equal("MyBot", ready.User.Username);
        Assert.True(ready.User.Bot);
        Assert.NotNull(ready.Shard);
        Assert.Equal(2, ready.Shard.Length);
        Assert.Equal(0, ready.Shard[0]);
        Assert.Equal(1, ready.Shard[1]);
    }

    [Fact]
    public void Serialize_QqSendMessageRequest_ShouldProduceCorrectJson()
    {
        // Arrange
        var request = new QqSendMessageRequest
        {
            Content = "Hello!",
            MsgId = "msg_original",
            MsgType = 0
        };

        // Act
        var json = JsonSerializer.Serialize(request, QqJsonContext.Default.QqSendMessageRequest);

        // Assert
        Assert.Contains("\"content\":\"Hello!\"", json);
        Assert.Contains("\"msg_id\":\"msg_original\"", json);
        Assert.Contains("\"msg_type\":0", json);
    }

    [Fact]
    public void QqEvent_WithUnknownOpcode_ShouldStillParse()
    {
        // Arrange
        var json = """
        {
            "op": 99,
            "d": "test"
        }
        """;

        // Act
        var evt = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqEvent);

        // Assert
        Assert.NotNull(evt);
        Assert.Equal(99, evt.Op);
    }

    [Fact]
    public void QqTokenResponse_ShouldParseCorrectly()
    {
        // Arrange
        var json = """
        {
            "code": 0,
            "message": "",
            "access_token": "abc.def.ghi",
            "expires_in": "7200"
        }
        """;

        // Act
        var response = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqTokenResponse);

        // Assert
        Assert.NotNull(response);
        Assert.Equal(0, response.Code);
        Assert.Equal("abc.def.ghi", response.AccessToken);
        Assert.Equal("7200", response.ExpiresIn);
    }

    [Fact]
    public void QqAccessToken_ExpiryCalculation_ShouldBeCorrect()
    {
        // Arrange
        var acquiredAt = new DateTimeOffset(2026, 5, 30, 10, 0, 0, TimeSpan.Zero);
        var token = new QqAccessToken
        {
            Token = "test_token",
            ExpiresInSeconds = 7200,
            AcquiredAt = acquiredAt
        };

        // Assert
        var expectedExpiry = acquiredAt.AddSeconds(7200);
        Assert.Equal(expectedExpiry, token.ExpiresAt);
        Assert.False(token.IsExpiredOrAboutToExpire(TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public void QqAccessToken_IsExpiredOrAboutToExpire_ShouldReturnTrueForExpired()
    {
        // Arrange
        var acquiredAt = DateTimeOffset.UtcNow.AddHours(-3); // 3 hours ago
        var token = new QqAccessToken
        {
            Token = "test_token",
            ExpiresInSeconds = 7200,
            AcquiredAt = acquiredAt
        };

        // Assert
        Assert.True(token.IsExpiredOrAboutToExpire(TimeSpan.FromSeconds(15)));
    }
}
