using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace QqPiGateway.Auth;

/// <summary>
/// Manages QQ Bot credential persistence (load/save from auth.json).
/// </summary>
public class QrAuthService
{
    private readonly ILogger<QrAuthService> _logger;

    private static readonly string AuthDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".qqpi");

    private static readonly string AuthFilePath = Path.Combine(AuthDir, "auth.json");

    public QrAuthService(ILogger<QrAuthService> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Load existing credential from auth.json if it exists.
    /// </summary>
    public async Task<QqCredential?> LoadExistingCredentialAsync(CancellationToken ct = default)
    {
        if (!File.Exists(AuthFilePath))
        {
            _logger.LogDebug("No existing credential file found at {Path}", AuthFilePath);
            return null;
        }

        try
        {
            var json = await File.ReadAllTextAsync(AuthFilePath, ct);
            var credential = JsonSerializer.Deserialize(json, AuthJsonContext.Default.QqCredential);

            if (credential is null)
            {
                _logger.LogWarning("Credential file at {Path} is malformed", AuthFilePath);
                return null;
            }

            _logger.LogInformation("Loaded existing credential for AppId {AppId}", credential.AppId);
            return credential;
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to parse credential file at {Path}", AuthFilePath);
            return null;
        }
    }

    /// <summary>
    /// Persist credential to auth.json.
    /// </summary>
    public async Task SaveCredentialAsync(QqCredential credential, CancellationToken ct = default)
    {
        Directory.CreateDirectory(AuthDir);

        var json = JsonSerializer.Serialize(credential, AuthJsonContext.Default.QqCredential);
        await File.WriteAllTextAsync(AuthFilePath, json, ct);

        _logger.LogInformation("Credential saved to {Path}", AuthFilePath);
    }
}

#region JSON Source Generators

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    WriteIndented = true)]
[JsonSerializable(typeof(QqCredential))]
internal partial class AuthJsonContext : JsonSerializerContext
{
}

#endregion
