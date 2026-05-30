using System.Net;
using Moq;
using Microsoft.Extensions.Logging;
using QqPiGateway.QQ;
using QqPiGateway.QQ.Models;
using Xunit;

namespace QqPiGateway.Tests;

/// <summary>
/// Tests for OAuth 2.0 token management.
/// </summary>
public class QqAuthClientTests
{
    private readonly Mock<IHttpClientFactory> _httpClientFactoryMock;
    private readonly Mock<ILogger<QqAuthClient>> _loggerMock;

    public QqAuthClientTests()
    {
        _httpClientFactoryMock = new Mock<IHttpClientFactory>();
        _loggerMock = new Mock<ILogger<QqAuthClient>>();
    }

    [Fact]
    public async Task GetAccessTokenAsync_FirstCall_ShouldFetchToken()
    {
        // Arrange
        var appId = "test_app";
        var clientSecret = "test_secret";
        var client = CreateClientWithTokenResponse(appId, clientSecret, """
        {
            "code": 0,
            "message": "",
            "access_token": "test_token_abc",
            "expires_in": "7200"
        }
        """);

        // Act
        var token = await client.GetAccessTokenAsync(CancellationToken.None);

        // Assert
        Assert.Equal("test_token_abc", token);
    }

    [Fact]
    public async Task GetAccessTokenAsync_CachedToken_ShouldNotFetchAgain()
    {
        // Arrange: Create a mock handler that counts calls
        var callCount = 0;
        var handler = new MockHttpMessageHandler(async request =>
        {
            callCount++;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                {
                    "code": 0,
                    "message": "",
                    "access_token": "test_token_abc",
                    "expires_in": "7200"
                }
                """)
            };
        });

        var httpClient = new HttpClient(handler);
        _httpClientFactoryMock.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(httpClient);

        var client = new QqAuthClient(
            _httpClientFactoryMock.Object,
            _loggerMock.Object,
            "test_app",
            "test_secret");

        // Act: Fetch twice
        var token1 = await client.GetAccessTokenAsync(CancellationToken.None);
        var token2 = await client.GetAccessTokenAsync(CancellationToken.None);

        // Assert: Only 1 HTTP call (second uses cache)
        Assert.Equal(1, callCount);
        Assert.Equal("test_token_abc", token1);
        Assert.Equal("test_token_abc", token2);
    }

    [Fact]
    public async Task GetAccessTokenAsync_ConcurrentCalls_ShouldOnlyFetchOnce()
    {
        // Arrange
        var callCount = 0;
        var handler = new MockHttpMessageHandler(async request =>
        {
            await Task.Delay(100); // Simulate network delay
            callCount++;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                {
                    "code": 0,
                    "message": "",
                    "access_token": "test_token_abc",
                    "expires_in": "7200"
                }
                """)
            };
        });

        var httpClient = new HttpClient(handler);
        _httpClientFactoryMock.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(httpClient);

        var client = new QqAuthClient(
            _httpClientFactoryMock.Object,
            _loggerMock.Object,
            "test_app",
            "test_secret");

        // Act: Fire 3 concurrent requests
        var tasks = Enumerable.Range(0, 3)
            .Select(_ => client.GetAccessTokenAsync(CancellationToken.None))
            .ToArray();

        var tokens = await Task.WhenAll(tasks);

        // Assert: Only 1 HTTP call due to semaphore
        Assert.Equal(1, callCount);
        Assert.All(tokens, t => Assert.Equal("test_token_abc", t));
    }

    [Fact]
    public async Task RunRefreshLoopAsync_ShouldRefreshTokenAfterExpiry()
    {
        // Arrange: Create a token that expires very quickly
        var callCount = 0;
        var handler = new MockHttpMessageHandler(async request =>
        {
            callCount++;
            var tokenJson = "{\"code\":0,\"message\":\"\",\"access_token\":\"token_" + callCount + "\",\"expires_in\":\"1\"}";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(tokenJson)
            };
        });

        var httpClient = new HttpClient(handler);
        _httpClientFactoryMock.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(httpClient);

        var client = new QqAuthClient(
            _httpClientFactoryMock.Object,
            _loggerMock.Object,
            "test_app",
            "test_secret");

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Get the first token (initializes _currentToken)
        var initialToken = await client.GetAccessTokenAsync(CancellationToken.None);
        Assert.Equal("token_1", initialToken);

        // Start refresh loop
        var refreshTask = Task.Run(() => client.RunRefreshLoopAsync(cts.Token), cts.Token);

        // Wait for enough time for the loop to do refreshes
        await Task.Delay(TimeSpan.FromSeconds(3));
        cts.Cancel();

        try { await refreshTask; } catch (OperationCanceledException) { }
        catch (QqApiException) { } // May throw due to max retries

        // Assert: Should have refreshed at least once more after initial fetch
        Assert.True(callCount >= 2, $"Expected >=2 refreshes, got {callCount}");
    }

    [Fact]
    public async Task GetAccessTokenAsync_ApiError_ShouldThrowQqApiException()
    {
        // Arrange: Token API returns error
        var handler = new MockHttpMessageHandler(request =>
        {
            return new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("Internal Server Error")
            };
        });

        var httpClient = new HttpClient(handler);
        _httpClientFactoryMock.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(httpClient);

        var client = new QqAuthClient(
            _httpClientFactoryMock.Object,
            _loggerMock.Object,
            "test_app",
            "test_secret");

        // Act & Assert
        var ex = await Assert.ThrowsAsync<QqApiException>(() =>
            client.GetAccessTokenAsync(CancellationToken.None));

        Assert.Equal(500, ex.HttpStatusCode);
    }

    [Fact]
    public async Task GetAccessTokenAsync_EmptyResponse_ShouldThrowQqApiException()
    {
        // Arrange: Token API returns 200 but empty body
        var handler = new MockHttpMessageHandler(request =>
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}")
            };
        });

        var httpClient = new HttpClient(handler);
        _httpClientFactoryMock.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(httpClient);

        var client = new QqAuthClient(
            _httpClientFactoryMock.Object,
            _loggerMock.Object,
            "test_app",
            "test_secret");

        // Act & Assert
        await Assert.ThrowsAsync<QqApiException>(() =>
            client.GetAccessTokenAsync(CancellationToken.None));
    }

    private QqAuthClient CreateClientWithTokenResponse(string appId, string secret, string tokenJson)
    {
        var handler = new MockHttpMessageHandler(request =>
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(tokenJson)
            };
        });

        var httpClient = new HttpClient(handler);
        _httpClientFactoryMock.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(httpClient);

        return new QqAuthClient(
            _httpClientFactoryMock.Object,
            _loggerMock.Object,
            appId,
            secret);
    }
}

/// <summary>
/// Helper class that provides a mock HTTP message handler with a configurable response.
/// </summary>
internal class MockHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handlerFunc;

    public MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handlerFunc)
        : this(req => Task.FromResult(handlerFunc(req)))
    {
    }

    public MockHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handlerFunc)
    {
        _handlerFunc = handlerFunc;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        return await _handlerFunc(request);
    }
}
