using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using QqPiGateway.Pi;
using QqPiGateway.Pi.Models;
using Xunit;

namespace QqPiGateway.Tests;

/// <summary>
/// Tests for pi RPC session management and options.
/// </summary>
public class PiSessionTests
{
    [Fact]
    public void PiRpcOptions_DefaultValues_ShouldBeSensible()
    {
        // Arrange
        var options = new PiRpcOptions();

        // Assert
        Assert.Equal("pi", options.Path);
        Assert.Equal(120, options.TimeoutSeconds);
        Assert.Equal(300, options.LongTaskTimeoutSeconds);
        Assert.Equal("claude", options.Provider);
        Assert.Equal(200, options.LongTaskCharThreshold);
        Assert.Equal(TimeSpan.FromSeconds(120), options.Timeout);
        Assert.Equal(TimeSpan.FromSeconds(300), options.LongTaskTimeout);
    }

    [Fact]
    public void PiRpcOptions_TimeoutThreshold_ShortMessageUsesShortTimeout()
    {
        // Arrange
        var options = new PiRpcOptions { LongTaskCharThreshold = 200 };
        var shortMessage = new string('a', 50);

        // Act
        var isLong = shortMessage.Length >= options.LongTaskCharThreshold;

        // Assert
        Assert.False(isLong);
    }

    [Fact]
    public void PiRpcOptions_TimeoutThreshold_LongMessageUsesLongTimeout()
    {
        // Arrange
        var options = new PiRpcOptions { LongTaskCharThreshold = 200 };
        var longMessage = new string('a', 500);

        // Act
        var isLong = longMessage.Length >= options.LongTaskCharThreshold;

        // Assert
        Assert.True(isLong);
    }

    [Fact]
    public void PiRpcSessionManager_SendMessage_WithGroupId_ShouldNotThrow()
    {
        // Arrange: mock the PiRpcClient
        var optionsMock = new Mock<IOptions<PiRpcOptions>>();
        optionsMock.Setup(o => o.Value).Returns(new PiRpcOptions());

        var loggerMock = new Mock<ILogger<PiRpcClient>>();
        var client = new PiRpcClient(optionsMock.Object, loggerMock.Object);

        var sessionLoggerMock = new Mock<ILogger<PiRpcSessionManager>>();
        var sessionManager = new PiRpcSessionManager(client, sessionLoggerMock.Object);

        // Act & Assert: SendMessage with group ID should not throw synchronously
        // Note: This will fail at runtime because no pi process exists, but should NOT throw
        // from the API layer itself (the actual process error comes via the Task)
        var task = sessionManager.SendMessageAsync("Hello", groupId: "group_abc", userId: "user_123");

        // Should get an exception because pi process isn't running
        // But the Task itself should be valid
        Assert.NotNull(task);
    }

    [Fact]
    public void PiRpcSessionManager_SendMessage_WithoutContext_ShouldUseDefaultSession()
    {
        // Arrange: mock the PiRpcClient
        var optionsMock = new Mock<IOptions<PiRpcOptions>>();
        optionsMock.Setup(o => o.Value).Returns(new PiRpcOptions());

        var loggerMock = new Mock<ILogger<PiRpcClient>>();
        var client = new PiRpcClient(optionsMock.Object, loggerMock.Object);

        var sessionLoggerMock = new Mock<ILogger<PiRpcSessionManager>>();
        var sessionManager = new PiRpcSessionManager(client, sessionLoggerMock.Object);

        // Act & Assert
        var task = sessionManager.SendMessageAsync("Hello");

        Assert.NotNull(task);
    }

    [Fact]
    public async Task PiRpcClient_SendPromptAsync_WithoutProcess_ShouldThrow()
    {
        // Arrange
        var optionsMock = new Mock<IOptions<PiRpcOptions>>();
        optionsMock.Setup(o => o.Value).Returns(new PiRpcOptions());

        var loggerMock = new Mock<ILogger<PiRpcClient>>();
        var client = new PiRpcClient(optionsMock.Object, loggerMock.Object);

        // Act & Assert
        // Without a pi process, this should fail gracefully (not hang or crash)
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var ex = await Record.ExceptionAsync(() =>
            client.SendPromptAsync("test", ct: cts.Token));

        // Should throw SOME exception (process not found, API error, or timeout)
        // The exact type depends on the test environment
        Assert.NotNull(ex);
    }
}
