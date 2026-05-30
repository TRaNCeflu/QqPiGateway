using System.Text.Json;
using QqPiGateway.QQ;
using QqPiGateway.QQ.Models;

namespace QqPiGateway.Tests;

/// <summary>
/// Tests for QQ Bot API DTO serialization/deserialization.
/// </summary>
public class QqDtoTests
{
    // ─── QqTokenRequest ─────────────────────────────────────────────

    [Fact]
    public void QqTokenRequest_SerializesCorrectly()
    {
        var request = new QqTokenRequest
        {
            AppId = "test_app_id",
            ClientSecret = "test_secret"
        };

        var json = JsonSerializer.Serialize(request, QqJsonContext.Default.QqTokenRequest);
        var parsed = JsonDocument.Parse(json);

        Assert.Equal("test_app_id", parsed.RootElement.GetProperty("appId").GetString());
        Assert.Equal("test_secret", parsed.RootElement.GetProperty("clientSecret").GetString());
    }

    [Fact]
    public void QqTokenRequest_DeserializesCorrectly()
    {
        var json = """{"appId": "my_app", "clientSecret": "my_secret"}""";

        var result = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqTokenRequest);

        Assert.NotNull(result);
        Assert.Equal("my_app", result!.AppId);
        Assert.Equal("my_secret", result.ClientSecret);
    }

    // ─── QqTokenResponse ────────────────────────────────────────────

    [Fact]
    public void QqTokenResponse_DeserializesWithStringExpiresIn()
    {
        var json = """
            {
                "code": 0,
                "message": "",
                "access_token": "eyJhbGciOiJIUzI1NiJ9.dGVzdA.test",
                "expires_in": "7200"
            }
            """;

        var result = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqTokenResponse);

        Assert.NotNull(result);
        Assert.Equal(0, result!.Code);
        Assert.Equal("eyJhbGciOiJIUzI1NiJ9.dGVzdA.test", result.AccessToken);
        Assert.Equal("7200", result.ExpiresIn);
    }

    // ─── QqAccessToken ──────────────────────────────────────────────

    [Fact]
    public void QqAccessToken_IsExpiredOrAboutToExpire_ReturnsTrueWhenExpired()
    {
        var token = new QqAccessToken
        {
            Token = "expired_token",
            ExpiresInSeconds = 7200,
            AcquiredAt = DateTimeOffset.UtcNow.AddHours(-2).AddMinutes(-1)
        };

        Assert.True(token.IsExpiredOrAboutToExpire(TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public void QqAccessToken_IsExpiredOrAboutToExpire_ReturnsFalseWhenFresh()
    {
        var token = new QqAccessToken
        {
            Token = "fresh_token",
            ExpiresInSeconds = 7200,
            AcquiredAt = DateTimeOffset.UtcNow
        };

        Assert.False(token.IsExpiredOrAboutToExpire(TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public void QqAccessToken_IsExpiredOrAboutToExpire_ReturnsTrueWithinBuffer()
    {
        var token = new QqAccessToken
        {
            Token = "about_to_expire",
            ExpiresInSeconds = 7200,
            AcquiredAt = DateTimeOffset.UtcNow.AddSeconds(-7100)
        };

        Assert.True(token.IsExpiredOrAboutToExpire(TimeSpan.FromSeconds(180)));
        Assert.False(token.IsExpiredOrAboutToExpire(TimeSpan.FromSeconds(50)));
    }

    // ─── QqEvent ────────────────────────────────────────────────────

    [Fact]
    public void QqEvent_DispatchFrame_DeserializesCorrectly()
    {
        var json = """
            {
                "op": 0,
                "s": 42,
                "t": "C2C_MESSAGE_CREATE",
                "id": "event_123",
                "d": {
                    "content": "Hello!"
                }
            }
            """;

        var result = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqEvent);

        Assert.NotNull(result);
        Assert.Equal(0, result!.Op);
        Assert.Equal(42u, result.S);
        Assert.Equal("C2C_MESSAGE_CREATE", result.T);
        Assert.Equal("event_123", result.Id);
        Assert.NotNull(result.D);
        Assert.Equal("Hello!", result.D!.Value.GetProperty("content").GetString());
    }

    [Fact]
    public void QqEvent_HeartbeatAckFrame_DeserializesCorrectly()
    {
        var json = """{"op": 11, "d": null}""";

        var result = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqEvent);

        Assert.NotNull(result);
        Assert.Equal(11, result!.Op);
    }

    // ─── QqHelloData ────────────────────────────────────────────────

    [Fact]
    public void QqHelloData_DeserializesCorrectly()
    {
        var json = """{"heartbeat_interval": 30000}""";

        var result = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqHelloData);

        Assert.NotNull(result);
        Assert.Equal(30000, result!.HeartbeatInterval);
    }

    // ─── QqReadyData ────────────────────────────────────────────────

    [Fact]
    public void QqReadyData_DeserializesCorrectly()
    {
        var json = """
            {
                "version": 1,
                "session_id": "abc-def-123",
                "user": {
                    "id": "bot_user_id",
                    "username": "MyBot",
                    "bot": true
                },
                "shard": [0, 1]
            }
            """;

        var result = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqReadyData);

        Assert.NotNull(result);
        Assert.Equal(1, result!.Version);
        Assert.Equal("abc-def-123", result.SessionId);
        Assert.Equal("bot_user_id", result.User.Id);
        Assert.Equal("MyBot", result.User.Username);
        Assert.True(result.User.Bot);
        Assert.NotNull(result.Shard);
        Assert.Equal([0, 1], result.Shard);
    }

    // ─── QqMessagePayload ──────────────────────────────────────────

    [Fact]
    public void QqMessagePayload_C2CMessage_DeserializesCorrectly()
    {
        var json = """
            {
                "id": "msg_001",
                "content": "Hello bot!",
                "author": {
                    "id": "user_openid",
                    "username": "User123"
                },
                "group_id": "",
                "channel_id": "",
                "timestamp": "2026-05-30T10:00:00+08:00"
            }
            """;

        var result = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqMessagePayload);

        Assert.NotNull(result);
        Assert.Equal("msg_001", result!.Id);
        Assert.Equal("Hello bot!", result.Content);
        Assert.Equal("user_openid", result.Author.Id);
        Assert.Equal("User123", result.Author.Username);
        Assert.Equal("", result.GroupId);
    }

    [Fact]
    public void QqMessagePayload_GroupAtMessage_DeserializesCorrectly()
    {
        var json = """
            {
                "id": "msg_002",
                "content": "@bot hello",
                "author": {
                    "id": "user_openid_2",
                    "username": "GroupUser"
                },
                "group_id": "group_456",
                "channel_id": "channel_789",
                "timestamp": "2026-05-30T11:00:00+08:00",
                "mention_everyone": false
            }
            """;

        var result = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqMessagePayload);

        Assert.NotNull(result);
        Assert.Equal("msg_002", result!.Id);
        Assert.Equal("@bot hello", result.Content);
        Assert.Equal("group_456", result.GroupId);
        Assert.Equal("channel_789", result.ChannelId);
        Assert.False(result.MentionEveryone);
    }

    // ─── QqGatewayData ─────────────────────────────────────────────

    [Fact]
    public void QqGatewayData_DeserializesCorrectly()
    {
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

        var result = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqGatewayData);

        Assert.NotNull(result);
        Assert.Equal("wss://api.sgroup.qq.com/websocket/", result!.Url);
        Assert.Equal(1, result.Shards);
        Assert.NotNull(result.SessionStartLimit);
        Assert.Equal(1000, result.SessionStartLimit!.Total);
        Assert.Equal(999, result.SessionStartLimit.Remaining);
        Assert.Equal(86400000, result.SessionStartLimit.ResetAfter);
        Assert.Equal(1, result.SessionStartLimit.MaxConcurrency);
    }

    // ─── QqSendMessageRequest ──────────────────────────────────────

    [Fact]
    public void QqSendMessageRequest_SerializesCorrectly()
    {
        var request = new QqSendMessageRequest
        {
            Content = "Hello!",
            MsgId = "original_msg_001",
            MsgType = 0
        };

        var json = JsonSerializer.Serialize(request, QqJsonContext.Default.QqSendMessageRequest);
        var parsed = JsonDocument.Parse(json);

        Assert.Equal("Hello!", parsed.RootElement.GetProperty("content").GetString());
        Assert.Equal(0, parsed.RootElement.GetProperty("msg_type").GetInt32());
        Assert.Equal("original_msg_001", parsed.RootElement.GetProperty("msg_id").GetString());
    }

    // ─── QqSendMessageResponse ─────────────────────────────────────

    [Fact]
    public void QqSendMessageResponse_DeserializesCorrectly()
    {
        var json = """{"id": "sent_msg_001", "timestamp": "2026-05-30T12:00:00Z"}""";

        var result = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqSendMessageResponse);

        Assert.NotNull(result);
        Assert.Equal("sent_msg_001", result!.Id);
        Assert.Equal("2026-05-30T12:00:00Z", result.Timestamp);
    }
}
