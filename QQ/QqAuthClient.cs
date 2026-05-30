using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using QqPiGateway.QQ.Models;

namespace QqPiGateway.QQ;

/// <summary>
/// Manages OAuth 2.0 access tokens for QQ Bot API.
/// Handles token acquisition, caching, and automatic refresh.
/// </summary>
public class QqAuthClient
{
    private const string TokenUrl = "https://bots.qq.com/app/getAppAccessToken";
    private const int ExpireBufferSeconds = 15;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<QqAuthClient> _logger;
    private readonly string _appId;
    private readonly string _clientSecret;

    /// <summary>
    /// The QQ Bot AppId used by this client.
    /// </summary>
    public string AppId => _appId;

    private QqAccessToken? _currentToken;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private int _consecutiveFailures;
    private const int MaxConsecutiveFailures = 10;

    public QqAuthClient(
        IHttpClientFactory httpClientFactory,
        ILogger<QqAuthClient> logger,
        string appId,
        string clientSecret)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _appId = appId;
        _clientSecret = clientSecret;
    }

    /// <summary>
    /// Get a valid access token, refreshing if necessary.
    /// </summary>
    public async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        // Fast path: token is still valid with buffer
        if (_currentToken is not null && !_currentToken.IsExpiredOrAboutToExpire(TimeSpan.FromSeconds(ExpireBufferSeconds)))
        {
            return _currentToken.Token;
        }

        // Need refresh — use semaphore to prevent concurrent refresh
        await _refreshLock.WaitAsync(ct);
        try
        {
            // Double-check after acquiring lock
            if (_currentToken is not null && !_currentToken.IsExpiredOrAboutToExpire(TimeSpan.FromSeconds(ExpireBufferSeconds)))
            {
                return _currentToken.Token;
            }

            await RefreshTokenAsync(ct);
            return _currentToken!.Token;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    /// <summary>
    /// Background refresh loop. Runs until cancelled.
    /// Refreshes the token approximately 15 seconds before expiry.
    /// </summary>
    public async Task RunRefreshLoopAsync(CancellationToken ct)
    {
        _logger.LogInformation("Token refresh loop started for AppId {AppId}", _appId);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Ensure we have an initial token
                if (_currentToken is null)
                {
                    await RefreshTokenAsync(ct);
                }

                // Calculate time until next refresh (15s before expiry)
                var buffer = TimeSpan.FromSeconds(ExpireBufferSeconds);
                var delay = _currentToken!.ExpiresAt - DateTimeOffset.UtcNow - buffer;

                // Add ±500ms randomization to avoid thundering herd
                var jitter = TimeSpan.FromMilliseconds(Random.Shared.Next(-500, 500));
                delay += jitter;

                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, ct);
                }
                else
                {
                    // Already past the refresh point, refresh immediately
                    await Task.Delay(TimeSpan.FromSeconds(1), ct);
                }

                // Refresh token (won't deadlock because we're outside the lock)
                await RefreshTokenAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Token refresh loop encountered error, retrying in 5s");
                _consecutiveFailures++;

                if (_consecutiveFailures >= MaxConsecutiveFailures)
                {
                    _logger.LogCritical("Token refresh failed {FailureCount} consecutive times, aborting", _consecutiveFailures);
                    throw new QqApiException(
                        $"Token refresh failed {MaxConsecutiveFailures} consecutive times",
                        0,
                        "TOKEN_REFRESH_FAILED");
                }

                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }

        _logger.LogInformation("Token refresh loop stopped");
    }

    /// <summary>
    /// Perform the actual token refresh HTTP call.
    /// </summary>
    private async Task RefreshTokenAsync(CancellationToken ct)
    {
        var request = new QqTokenRequest
        {
            AppId = _appId,
            ClientSecret = _clientSecret
        };

        var httpClient = _httpClientFactory.CreateClient();
        var jsonContent = JsonContent.Create(request, QqJsonContext.Default.QqTokenRequest);

        using var response = await httpClient.PostAsync(TokenUrl, jsonContent, ct);

        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(ct);
            _logger.LogError(
                "Token API returned {StatusCode}: {ErrorBody}",
                (int)response.StatusCode,
                errorBody);
            throw new QqApiException(
                $"Token API returned {(int)response.StatusCode}",
                (int)response.StatusCode);
        }

        var body = await response.Content.ReadAsStringAsync(ct);
        QqTokenResponse? tokenResponse;
        try
        {
            tokenResponse = JsonSerializer.Deserialize(body, QqJsonContext.Default.QqTokenResponse);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to parse token response JSON");
            throw new QqApiException(
                $"Failed to parse token response: {ex.Message}",
                (int)response.StatusCode,
                inner: ex);
        }

        if (tokenResponse is null || string.IsNullOrEmpty(tokenResponse.AccessToken))
        {
            _logger.LogError("Token response from QQ API was null or empty");
            throw new QqApiException("Empty token response from QQ API", (int)response.StatusCode);
        }

        if (tokenResponse.Code != 0 && tokenResponse.Code != 200)
        {
            _logger.LogError("Token API returned error code {Code}: {Message}", tokenResponse.Code, tokenResponse.Message);
            throw new QqApiException(
                $"Token API error: {tokenResponse.Message}",
                (int)response.StatusCode,
                tokenResponse.Code.ToString());
        }

        var expiresIn = 7200; // Default fallback
        if (int.TryParse(tokenResponse.ExpiresIn, out var parsed))
        {
            expiresIn = parsed;
        }

        _currentToken = new QqAccessToken
        {
            Token = tokenResponse.AccessToken,
            ExpiresInSeconds = expiresIn,
            AcquiredAt = DateTimeOffset.UtcNow
        };

        _consecutiveFailures = 0; // Reset on success

        _logger.LogInformation(
            "Access token refreshed, expires in {ExpiresIn}s at {ExpiresAt}",
            expiresIn,
            _currentToken.ExpiresAt);
    }
}
