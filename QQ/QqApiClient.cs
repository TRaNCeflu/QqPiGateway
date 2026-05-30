using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using QqPiGateway.QQ.Models;

namespace QqPiGateway.QQ;

/// <summary>
/// REST API client for sending messages to QQ channels and users.
/// All calls use the access token provided by <see cref="QqAuthClient"/>.
/// </summary>
public class QqApiClient
{
    private static readonly Uri BaseUri = new("https://api.sgroup.qq.com");
    private const string GatewayEndpoint = "/gateway/bot";
    private const string C2cMessageTemplate = "/v2/users/{0}/messages";
    private const string GroupMessageTemplate = "/v2/groups/{0}/messages";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly QqAuthClient _authClient;
    private readonly ILogger<QqApiClient> _logger;

    public QqApiClient(
        IHttpClientFactory httpClientFactory,
        QqAuthClient authClient,
        ILogger<QqApiClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _authClient = authClient;
        _logger = logger;
    }

    /// <summary>
    /// Configure common headers for QQ Bot REST API calls.
    /// </summary>
    private void ConfigureCommonHeaders(HttpClient client)
    {
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Union-Appid", _authClient.AppId);
    }

    /// <summary>
    /// Get the WebSocket gateway URL from QQ Bot API.
    /// </summary>
    public async Task<QqGatewayData> GetGatewayAsync(CancellationToken ct)
    {
        _logger.LogDebug("Fetching WebSocket gateway URL");

        var token = await _authClient.GetAccessTokenAsync(ct);
        var httpClient = CreateClientWithToken(token);
        using var response = await httpClient.GetAsync(GatewayEndpoint, ct);

        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(ct);
            _logger.LogError(
                "Gateway endpoint returned {StatusCode}: {ErrorBody}",
                (int)response.StatusCode,
                errorBody);
            throw new QqApiException(
                $"Gateway endpoint returned {(int)response.StatusCode}",
                (int)response.StatusCode);
        }

        var body = await response.Content.ReadAsStringAsync(ct);
        var gateway = JsonSerializer.Deserialize(body, QqJsonContext.Default.QqGatewayData);

        if (gateway is null || string.IsNullOrEmpty(gateway.Url))
        {
            throw new QqApiException("Gateway response missing URL", (int)response.StatusCode);
        }

        _logger.LogInformation("Gateway URL obtained: {Url} (shards: {Shards})", gateway.Url, gateway.Shards);
        return gateway;
    }

    /// <summary>
    /// Send a text message to a C2C (private chat) user.
    /// </summary>
    /// <param name="userId">The QQ user's open ID.</param>
    /// <param name="content">Message content.</param>
    /// <param name="replyToMsgId">Optional message ID to reply to (for quoted replies).</param>
    public async Task<QqSendMessageResponse> SendC2CMessageAsync(
        string userId,
        string content,
        string? replyToMsgId = null,
        CancellationToken ct = default)
    {
        var url = string.Format(C2cMessageTemplate, userId);
        var request = new QqSendMessageRequest
        {
            Content = content,
            MsgId = replyToMsgId
        };

        return await SendMessageAsync(url, request, ct);
    }

    /// <summary>
    /// Send a text message to a QQ group.
    /// </summary>
    /// <param name="groupId">The group ID.</param>
    /// <param name="content">Message content.</param>
    /// <param name="replyToMsgId">Optional message ID to reply to (for quoted replies).</param>
    public async Task<QqSendMessageResponse> SendGroupMessageAsync(
        string groupId,
        string content,
        string? replyToMsgId = null,
        CancellationToken ct = default)
    {
        var url = string.Format(GroupMessageTemplate, groupId);
        var request = new QqSendMessageRequest
        {
            Content = content,
            MsgId = replyToMsgId
        };

        return await SendMessageAsync(url, request, ct);
    }

    /// <summary>
    /// Internal helper to send a message via REST API.
    /// </summary>
    private async Task<QqSendMessageResponse> SendMessageAsync(
        string url,
        QqSendMessageRequest request,
        CancellationToken ct)
    {
        var token = await _authClient.GetAccessTokenAsync(ct);
        var httpClient = CreateClientWithToken(token);

        try
        {
            var jsonContent = JsonContent.Create(request, QqJsonContext.Default.QqSendMessageRequest);
            using var response = await httpClient.PostAsync(url, jsonContent, ct);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(ct);
                _logger.LogError(
                    "Failed to send message to {Url}, status {StatusCode}: {ErrorBody}",
                    url,
                    (int)response.StatusCode,
                    errorBody);
                throw new QqApiException(
                    $"Message send failed: {response.StatusCode}",
                    (int)response.StatusCode);
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize(body, QqJsonContext.Default.QqSendMessageResponse);

            if (result is null)
            {
                throw new QqApiException("Empty response from message send", (int)response.StatusCode);
            }

            _logger.LogInformation(
                "Message sent to {Url}, msgId: {MsgId}",
                url,
                result.Id);

            return result;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Network error sending message to {Url}", url);
            throw new QqApiException($"Network error sending message: {ex.Message}", 0, inner: ex);
        }
    }

    /// <summary>
    /// Create an HttpClient with Authorization header for API calls.
    /// </summary>
    private HttpClient CreateAuthenticatedClient()
    {
        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = BaseUri;
        ConfigureCommonHeaders(client);
        return client;
    }

    /// <summary>
    /// Send a typing indicator ("对方正在输入...") to a C2C user.
    /// Only works for C2C; silently ignored for groups.
    /// </summary>
    public async Task SendTypingIndicatorAsync(
        string userId,
        string? replyToMsgId = null,
        CancellationToken ct = default)
    {
        var url = string.Format(C2cMessageTemplate, userId);
        var request = new QqSendMessageRequest
        {
            Content = string.Empty,
            MsgType = 6,
            MsgId = replyToMsgId,
            InputNotify = new QqInputNotify()
        };

        var token = await _authClient.GetAccessTokenAsync(ct);
        var httpClient = CreateClientWithToken(token);

        try
        {
            var jsonContent = JsonContent.Create(request, QqJsonContext.Default.QqSendMessageRequest);
            using var response = await httpClient.PostAsync(url, jsonContent, ct);
            // Typing indicator is best-effort; log failures at debug level
            if (!response.IsSuccessStatusCode && _logger.IsEnabled(LogLevel.Debug))
            {
                var errorBody = await response.Content.ReadAsStringAsync(ct);
                _logger.LogDebug("Typing indicator returned {StatusCode}: {Error}",
                    (int)response.StatusCode, errorBody);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to send typing indicator (non-fatal)");
        }
    }

    /// <summary>
    /// Create an HttpClient with a specific token.
    /// </summary>
    private HttpClient CreateClientWithToken(string token)
    {
        var client = _httpClientFactory.CreateClient();
        client.BaseAddress = BaseUri;
        client.DefaultRequestHeaders.Authorization = new("QQBot", token);
        ConfigureCommonHeaders(client);
        return client;
    }
}
