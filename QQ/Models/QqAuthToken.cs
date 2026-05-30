using System.Text.Json.Serialization;

namespace QqPiGateway.QQ.Models;

/// <summary>
/// Request to get an OAuth 2.0 access token from QQ Bot API.
/// </summary>
internal record QqTokenRequest
{
    [JsonPropertyName("appId")]
    public required string AppId { get; init; }

    [JsonPropertyName("clientSecret")]
    public required string ClientSecret { get; init; }
}

/// <summary>
/// Response containing the OAuth 2.0 access token.
/// Note: expires_in comes as a string from the API.
/// </summary>
internal record QqTokenResponse
{
    [JsonPropertyName("code")]
    public int Code { get; init; }

    [JsonPropertyName("message")]
    public string? Message { get; init; }

    [JsonPropertyName("access_token")]
    public required string AccessToken { get; init; }

    [JsonPropertyName("expires_in")]
    public required string ExpiresIn { get; init; }
}

/// <summary>
/// Parsed access token with computed expiry.
/// </summary>
public record QqAccessToken
{
    /// <summary>OAuth 2.0 Bearer token.</summary>
    public required string Token { get; init; }

    /// <summary>UTC timestamp when this token was obtained.</summary>
    public DateTimeOffset AcquiredAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Token lifetime in seconds (typically 7200).</summary>
    public int ExpiresInSeconds { get; init; } = 7200;

    /// <summary>UTC timestamp when this token expires.</summary>
    public DateTimeOffset ExpiresAt => AcquiredAt.AddSeconds(ExpiresInSeconds);

    /// <summary>Whether the token has expired or is about to expire within the given buffer.</summary>
    public bool IsExpiredOrAboutToExpire(TimeSpan buffer) =>
        DateTimeOffset.UtcNow >= ExpiresAt - buffer;
}
