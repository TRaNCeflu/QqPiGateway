namespace QqPiGateway.Auth;

/// <summary>
/// Represents QQ Bot credentials obtained through QR-code authorization.
/// </summary>
public record QqCredential
{
    /// <summary>QQ Bot application ID.</summary>
    public required string AppId { get; init; }

    /// <summary>Decrypted client secret (AppSecret).</summary>
    public required string ClientSecret { get; init; }

    /// <summary>QQ user open ID who authorized the bot.</summary>
    public required string UserOpenId { get; init; }

    /// <summary>When the credential was obtained.</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
