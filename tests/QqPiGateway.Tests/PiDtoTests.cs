using System.Text.Json;
using QqPiGateway.Pi;
using QqPiGateway.Pi.Models;
using Xunit;

namespace QqPiGateway.Tests;

/// <summary>
/// Tests for pi RPC DTO serialization, commands, and event models.
/// </summary>
public class PiDtoTests
{
    [Fact]
    public void PiRpcCommand_Prompt_ShouldSerializeCorrectly()
    {
        // Arrange
        var cmd = PiRpcCommand.Prompt("Hello, pi!");

        // Act
        var json = JsonSerializer.Serialize(cmd, PiJsonContext.Default.PiRpcCommand);

        // Assert
        Assert.Contains("\"type\":\"prompt\"", json);
        Assert.Contains("\"message\":\"Hello, pi!\"", json);
    }

    [Fact]
    public void PiRpcCommand_Abort_ShouldSerializeCorrectly()
    {
        // Arrange
        var cmd = PiRpcCommand.Abort();

        // Act
        var json = JsonSerializer.Serialize(cmd, PiJsonContext.Default.PiRpcCommand);

        // Assert
        Assert.Contains("\"type\":\"abort\"", json);
        Assert.DoesNotContain("\"message\"", json);
    }

    [Fact]
    public void PiRpcCommand_SwitchSession_ShouldIncludeSessionPath()
    {
        // Arrange
        var cmd = PiRpcCommand.SwitchSession("/path/to/session.json");

        // Act
        var json = JsonSerializer.Serialize(cmd, PiJsonContext.Default.PiRpcCommand);

        // Assert
        Assert.Contains("\"type\":\"switch_session\"", json);
        Assert.Contains("\"sessionPath\":\"/path/to/session.json\"", json);
    }

    [Fact]
    public void PiRpcCommand_GetState_ShouldSerializeCorrectly()
    {
        // Arrange
        var cmd = PiRpcCommand.GetState();

        // Act
        var json = JsonSerializer.Serialize(cmd, PiJsonContext.Default.PiRpcCommand);

        // Assert
        Assert.Contains("\"type\":\"get_state\"", json);
    }

    [Fact]
    public void PiRpcCommand_NewSession_ShouldSerializeCorrectly()
    {
        // Arrange
        var cmd = PiRpcCommand.NewSession();

        // Act
        var json = JsonSerializer.Serialize(cmd, PiJsonContext.Default.PiRpcCommand);

        // Assert
        Assert.Contains("\"type\":\"new_session\"", json);
    }

    [Fact]
    public void Deserialize_AgentStart_ShouldParseCorrectly()
    {
        // Arrange
        var json = """{"type":"agent_start"}""";

        // Act
        var evt = JsonSerializer.Deserialize(json, PiJsonContext.Default.PiRpcEvent);

        // Assert
        Assert.NotNull(evt);
        Assert.Equal("agent_start", evt.Type);
    }

    [Fact]
    public void Deserialize_AgentEnd_ShouldParseCorrectly()
    {
        // Arrange
        var json = """{"type":"agent_end"}""";

        // Act
        var evt = JsonSerializer.Deserialize(json, PiJsonContext.Default.PiRpcEvent);

        // Assert
        Assert.NotNull(evt);
        Assert.Equal("agent_end", evt.Type);
    }

    [Fact]
    public void Deserialize_MessageUpdate_WithTextDelta_ShouldExtractDelta()
    {
        // Arrange
        var json = """
        {
            "type": "message_update",
            "message": { "id": "msg_123", "role": "assistant" },
            "assistantMessageEvent": {
                "type": "text_delta",
                "delta": "Hello, how can I help?",
                "contentIndex": 0
            }
        }
        """;

        // Act
        var evt = JsonSerializer.Deserialize(json, PiJsonContext.Default.PiRpcEvent);

        // Assert
        Assert.NotNull(evt);
        Assert.Equal("message_update", evt.Type);
        Assert.NotNull(evt.Message);
        Assert.Equal("msg_123", evt.Message.Value.GetProperty("id").GetString());
        Assert.NotNull(evt.AssistantMessageEvent);
        Assert.Equal("text_delta", evt.AssistantMessageEvent.Type);
        Assert.Equal("Hello, how can I help?", evt.AssistantMessageEvent.Delta);
        Assert.True(evt.IsTextDelta);
    }

    [Fact]
    public void Deserialize_ErrorEvent_ShouldExtractErrorInfo()
    {
        // Arrange
        var json = """
        {
            "type": "error",
            "error": {
                "message": "Something went wrong",
                "code": "INTERNAL_ERROR"
            }
        }
        """;

        // Act
        var evt = JsonSerializer.Deserialize(json, PiJsonContext.Default.PiRpcEvent);

        // Assert
        Assert.NotNull(evt);
        Assert.Equal("error", evt.Type);
        Assert.NotNull(evt.Error);
        Assert.Equal(JsonValueKind.Object, evt.Error.Value.ValueKind);
        Assert.Equal("Something went wrong", evt.Error.Value.GetProperty("message").GetString());
        Assert.Equal("INTERNAL_ERROR", evt.Error.Value.GetProperty("code").GetString());
    }

    [Fact]
    public void Deserialize_TurnStart_ShouldParseCorrectly()
    {
        // Arrange
        var json = """{"type":"turn_start"}""";

        // Act
        var evt = JsonSerializer.Deserialize(json, PiJsonContext.Default.PiRpcEvent);

        // Assert
        Assert.NotNull(evt);
        Assert.Equal("turn_start", evt.Type);
    }

    [Fact]
    public void IsTextDelta_ShouldReturnFalseForNonDeltaEvents()
    {
        // Arrange
        var evt = new PiRpcEvent { Type = "agent_start" };

        // Assert
        Assert.False(evt.IsTextDelta);
    }

    [Fact]
    public void IsTextDelta_ShouldReturnTrueForDeltaEvents()
    {
        // Arrange
        var evt = new PiRpcEvent
        {
            Type = "message_update",
            AssistantMessageEvent = new PiRpcAssistantEvent
            {
                Type = "text_delta",
                Delta = "some text"
            }
        };

        // Assert
        Assert.True(evt.IsTextDelta);
    }

    [Fact]
    public void PiRpcResponse_ShouldStoreAggregatedData()
    {
        // Arrange
        var response = new PiRpcResponse
        {
            Text = "Hello, world!",
            ChunkCount = 3,
            Duration = TimeSpan.FromSeconds(5),
            TimedOut = false
        };

        // Assert
        Assert.Equal("Hello, world!", response.Text);
        Assert.Equal(3, response.ChunkCount);
        Assert.Equal(TimeSpan.FromSeconds(5), response.Duration);
        Assert.False(response.TimedOut);
    }

    [Fact]
    public void PiRpcResponse_TimedOut_ShouldReflectTimeoutState()
    {
        // Arrange
        var timeoutResponse = new PiRpcResponse
        {
            Text = string.Empty,
            ChunkCount = 1,
            TimedOut = true
        };

        // Assert
        Assert.True(timeoutResponse.TimedOut);
        Assert.Empty(timeoutResponse.Text);
    }

    [Fact]
    public void PiRpcException_ShouldHaveExitCodeAndDuration()
    {
        // Arrange
        var duration = TimeSpan.FromSeconds(30);
        var ex = new PiRpcException("Process crashed", exitCode: 1, duration: duration, shouldRestart: true);

        // Assert
        Assert.Equal(1, ex.ExitCode);
        Assert.Equal(duration, ex.Duration);
        Assert.True(ex.ShouldRestart);
        Assert.Contains("Process crashed", ex.Message);
    }

    [Fact]
    public void PiRpcException_Fatal_ShouldNotRestart()
    {
        // Arrange
        var ex = new PiRpcException("Fatal error", shouldRestart: false);

        // Assert
        Assert.False(ex.ShouldRestart);
    }
}
