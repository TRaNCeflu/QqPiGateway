using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Moq.Protected;
using QqPiGateway.QQ;
using QqPiGateway.QQ.Models;

namespace QqPiGateway.Tests;

/// <summary>
/// Tests for QqAuthClient token management.
/// </summary>
public class QqAuthClientTests
{
    private const string TestAppId = "test_app_id";
    private const string TestClientSecret = "test_client_secret";
    private const string FakeToken = "eyJhbGciOiJIUzI1NiJ9.dGVzdA.fake";
    private static readonly Uri TokenUrl = new("https://bots.qq.com/app/getAppAccessToken");

    private static Mock<HttpMessageHandler> CreateSuccessHandler(string? tokenOverride = null)
    {
        var mock = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        var token = tokenOverride ?? FakeToken;

        mock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(r =>
                    r.Method == HttpMethod.Post &&
                    r.RequestUri == TokenUrl),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    code = 0,
                    message = "",
                    access_token = token,
                    expires_in = "7200"
                }))
            });

        return mock;
    }

    private static Mock<HttpMessageHandler> CreateErrorHandler(HttpStatusCode statusCode)
    {
        var mock = new Mock<HttpMessageHandler>(MockBehavior.Strict);

        mock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(r =>
                    r.Method == HttpMethod.Post &&
                    r.RequestUri == TokenUrl),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = statusCode,
                Content = new StringContent("{\"code\": 1, \"message\": \"error\"}")
            });

        return mock;
    }

    private static QqAuthClient CreateClient(Mock<HttpMessageHandler> handler)
    {
        var httpClientFactory = CreateHttpClientFactory(handler.Object);
        var logger = NullLogger<QqAuthClient>.Instance;
        return new QqAuthClient(httpClientFactory, logger, TestAppId, TestClientSecret);
    }

    private static IHttpClientFactory CreateHttpClientFactory(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler);
        var factoryMock = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        factoryMock
            .Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(client);
        return factoryMock.Object;
    }

    // ─── Token Acquisition ─────────────────────────────────────────

    [Fact]
    public async Task GetAccessTokenAsync_FetchesTokenOnFirstCall()
    {
        var handler = CreateSuccessHandler();
        var client = CreateClient(handler);

        var token = await client.GetAccessTokenAsync(CancellationToken.None);

        Assert.Equal(FakeToken, token);
    }

    [Fact]
    public async Task GetAccessTokenAsync_CachesToken_DoesNotCallHttpAgain()
    {
        var handler = CreateSuccessHandler();
        var client = CreateClient(handler);

        var token1 = await client.GetAccessTokenAsync(CancellationToken.None);
        Assert.Equal(FakeToken, token1);

        var token2 = await client.GetAccessTokenAsync(CancellationToken.None);
        Assert.Equal(FakeToken, token2);

        handler.Protected().Verify(
            "SendAsync",
            Times.Once(),
            ItExpr.Is<HttpRequestMessage>(r => r.Method == HttpMethod.Post),
            ItExpr.IsAny<CancellationToken>());
    }

    // ─── Error Handling ────────────────────────────────────────────

    [Fact]
    public async Task GetAccessTokenAsync_ThrowsQqApiException_OnHttpError()
    {
        var handler = CreateErrorHandler(HttpStatusCode.Unauthorized);
        var client = CreateClient(handler);

        var ex = await Assert.ThrowsAsync<QqApiException>(() =>
            client.GetAccessTokenAsync(CancellationToken.None));

        Assert.Equal(401, ex.HttpStatusCode);
    }

    [Fact]
    public async Task GetAccessTokenAsync_ThrowsQqApiException_OnEmptyToken()
    {
        var mock = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        mock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent("""{"code": 0, "access_token": "", "expires_in": "7200"}""")
            });

        var client = CreateClient(mock);

        var ex = await Assert.ThrowsAsync<QqApiException>(() =>
            client.GetAccessTokenAsync(CancellationToken.None));

        Assert.Contains("empty", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ─── Concurrency ───────────────────────────────────────────────

    [Fact]
    public async Task ConcurrentCalls_OnlyOneHttpRequest()
    {
        var handler = CreateSuccessHandler();
        var client = CreateClient(handler);

        var task1 = client.GetAccessTokenAsync(CancellationToken.None);
        var task2 = client.GetAccessTokenAsync(CancellationToken.None);
        var task3 = client.GetAccessTokenAsync(CancellationToken.None);

        var results = await Task.WhenAll(task1, task2, task3);

        Assert.All(results, t => Assert.Equal(FakeToken, t));

        handler.Protected().Verify(
            "SendAsync",
            Times.Once(),
            ItExpr.Is<HttpRequestMessage>(r => r.Method == HttpMethod.Post),
            ItExpr.IsAny<CancellationToken>());
    }

    // ─── AppId Exposure ────────────────────────────────────────────

    [Fact]
    public void AppId_ReturnsConfiguredValue()
    {
        var handler = CreateSuccessHandler();
        var client = CreateClient(handler);

        Assert.Equal(TestAppId, client.AppId);
    }
}
