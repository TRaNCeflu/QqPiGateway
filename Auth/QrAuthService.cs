using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using QRCoder;

namespace QqPiGateway.Auth;

/// <summary>
/// QQ Bot QR-code authorization flow.
/// Generates AES-256 key → creates bind task → displays QR → polls → decrypts → persists.
/// </summary>
public class QrAuthService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<QrAuthService> _logger;

    private static readonly string AuthDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".qqpi");

    private static readonly string AuthFilePath = Path.Combine(AuthDir, "auth.json");

    // QQ Bot API endpoints for QR authorization
    private const string CreateBindTaskUrl = "https://q.qq.com/lite/create_bind_task";
    private const string PollBindResultUrl = "https://q.qq.com/lite/poll_bind_result";

    // Polling configuration
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PollTimeout = TimeSpan.FromSeconds(120);

    // QR URL template
    private const string QrUrlTemplate = "https://q.qq.com/bot/bind?task_id={0}";

    public QrAuthService(IHttpClientFactory httpClientFactory, ILogger<QrAuthService> logger)
    {
        _httpClientFactory = httpClientFactory;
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
    /// Run the full QR-code authorization flow.
    /// </summary>
    /// <returns>The obtained credential.</returns>
    public async Task<QqCredential> AuthorizeAsync(CancellationToken ct)
    {
        _logger.LogInformation("Starting QR authorization flow");

        // Step 1: Generate AES-256 key
        var aesKey = GenerateAesKey();
        var base64Key = Convert.ToBase64String(aesKey);
        _logger.LogDebug("Generated AES-256 key");

        // Step 2: Create bind task
        var bindTaskResponse = await CreateBindTaskAsync(base64Key, ct);
        var taskId = bindTaskResponse.TaskId;
        _logger.LogInformation("Bind task created: {TaskId}", taskId);

        // Step 3: Display QR code
        var qrUrl = string.Format(QrUrlTemplate, taskId);
        await DisplayQrCodeAsync(qrUrl, taskId);
        _logger.LogInformation("QR code displayed. Please scan with QQ.");

        // Step 4: Poll bind result
        var pollResult = await PollBindResultAsync(taskId, ct);

        // Step 5: Decrypt client secret
        var encryptedSecret = pollResult.EncryptSecret ?? throw new QrAuthException("Encrypted secret is null in poll result", pollResult.Status);
        var clientSecret = DecryptClientSecret(aesKey, encryptedSecret);
        _logger.LogInformation("Successfully decrypted client secret");

        // Step 6: Persist credential
        var credential = new QqCredential
        {
            AppId = pollResult.BotAppId ?? throw new QrAuthException("Bot AppId is null in poll result", pollResult.Status),
            ClientSecret = clientSecret,
            UserOpenId = pollResult.UserOpenId ?? throw new QrAuthException("User open ID is null in poll result", pollResult.Status),
            CreatedAt = DateTimeOffset.UtcNow
        };

        await PersistCredentialAsync(credential, ct);

        // Clean up QR image
        CleanupQrImage(taskId);

        _logger.LogInformation("Authorization successful for AppId {AppId}", credential.AppId);
        return credential;
    }

    /// <summary>
    /// Generate a cryptographically random 256-bit AES key.
    /// </summary>
    private static byte[] GenerateAesKey()
    {
        var key = new byte[32]; // 256 bits
        RandomNumberGenerator.Fill(key);
        return key;
    }

    /// <summary>
    /// Create a bind task via QQ API.
    /// </summary>
    private async Task<CreateBindTaskData> CreateBindTaskAsync(string base64Key, CancellationToken ct)
    {
        var httpClient = _httpClientFactory.CreateClient();

        var payload = new CreateBindTaskRequest { Key = base64Key };
        var jsonContent = JsonContent.Create(payload, AuthJsonContext.Default.CreateBindTaskRequest);

        HttpResponseMessage response;
        try
        {
            response = await httpClient.PostAsync(CreateBindTaskUrl, jsonContent, ct);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Network error creating bind task");
            throw new QrAuthException("Failed to create bind task due to network error", null);
        }

        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadAsStringAsync(ct);
        var result = JsonSerializer.Deserialize(body, AuthJsonContext.Default.ApiResponseCreateBindTaskData);

        if (result?.RetCode != 0 || result?.Data is null)
        {
            _logger.LogError("Create bind task failed: retcode={RetCode}", result?.RetCode);
            throw new QrAuthException($"Create bind task failed with retcode {result?.RetCode}", result?.RetCode);
        }

        return result.Data;
    }

    /// <summary>
    /// Display QR code in terminal (ASCII art) and save as PNG file.
    /// </summary>
    private async Task DisplayQrCodeAsync(string url, string taskId)
    {
        _logger.LogDebug("Generating QR code for URL: {Url}", url);

        using var generator = new QRCodeGenerator();
        var qrData = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);

        // ASCII art for terminal display
        var ascii = new StringBuilder();
        ascii.AppendLine();
        ascii.AppendLine("┌───────────────────────────────────────────────────────┐");
        ascii.AppendLine("│     请使用 QQ 扫描下方二维码以授权机器人              │");
        ascii.AppendLine("│     Please scan the QR code with QQ to authorize     │");
        ascii.AppendLine("├───────────────────────────────────────────────────────┤");

        var moduleMatrix = qrData.ModuleMatrix;
        var rows = moduleMatrix.Count;
        for (var y = 0; y < rows; y++)
        {
            ascii.Append("│ ");
            var row = moduleMatrix[y];
            for (var x = 0; x < row.Count; x++)
            {
                ascii.Append(row[x] ? "██" : "  ");
            }
            ascii.AppendLine(" │");
        }

        ascii.AppendLine("├───────────────────────────────────────────────────────┤");
        ascii.AppendLine($"│ Task ID: {taskId,-50}│");
        ascii.AppendLine("└───────────────────────────────────────────────────────┘");

        Console.WriteLine(ascii.ToString());

        // Save as PNG file in current working directory
        try
        {
            using var pngQrCode = new PngByteQRCode(qrData);
            var pngBytes = pngQrCode.GetGraphic(4);

            var imagePath = Path.Combine(Environment.CurrentDirectory, $"qr-{taskId}.png");
            await File.WriteAllBytesAsync(imagePath, pngBytes);

            _logger.LogInformation("QR code image saved to {ImagePath}", imagePath);
            Console.WriteLine($"QR code image also saved to: {imagePath}");
            Console.WriteLine("Scan the QR code with your QQ app to authorize the bot.");
            Console.WriteLine();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to save QR code PNG image (non-fatal)");
        }
    }

    /// <summary>
    /// Poll bind result until the user scans the QR code or timeout.
    /// </summary>
    private async Task<PollBindResultData> PollBindResultAsync(string taskId, CancellationToken ct)
    {
        var httpClient = _httpClientFactory.CreateClient();
        var deadline = DateTimeOffset.UtcNow + PollTimeout;

        while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(PollInterval, ct);

            var payload = new PollBindResultRequest { TaskId = taskId };
            var jsonContent = JsonContent.Create(payload, AuthJsonContext.Default.PollBindResultRequest);

            HttpResponseMessage response;
            try
            {
                response = await httpClient.PostAsync(PollBindResultUrl, jsonContent, ct);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "Network error polling bind result, retrying...");
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Poll bind result returned {StatusCode}, retrying...", response.StatusCode);
                continue;
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize(body, AuthJsonContext.Default.ApiResponsePollBindResultData);

            if (result?.RetCode != 0)
            {
                _logger.LogWarning("Poll bind result retcode={RetCode}, retrying...", result?.RetCode);
                continue;
            }

            var data = result!.Data;
            if (data is null)
            {
                continue;
            }

            switch (data.Status)
            {
                case 0:
                    _logger.LogDebug("Waiting for QR scan... (status=0)");
                    break;
                case 1:
                    _logger.LogInformation("QR code scanned, waiting for confirmation... (status=1)");
                    break;
                case 2 when !string.IsNullOrEmpty(data.BotAppId):
                    _logger.LogInformation("Authorization confirmed! (status=2)");
                    return data;
                case 2:
                    _logger.LogWarning("Bind task expired (status=2, no data)");
                    throw new QrAuthException("QR code expired, please restart authorization", 2);
                default:
                    _logger.LogWarning("Unknown poll status: {Status}", data.Status);
                    break;
            }
        }

        ct.ThrowIfCancellationRequested();

        _logger.LogError("Poll bind result timed out after {Timeout}s", PollTimeout.TotalSeconds);
        throw new QrAuthException("QR authorization timed out", null);
    }

    /// <summary>
    /// Decrypt the client secret using AES-256-GCM.
    /// Expected format: nonce (12 bytes) || ciphertext || tag (16 bytes).
    /// </summary>
    private static string DecryptClientSecret(byte[] key, string base64Encrypted)
    {
        var combined = Convert.FromBase64String(base64Encrypted);

        if (combined.Length < 12 + 16)
        {
            throw new QrAuthException("Encrypted secret is too short", null);
        }

        // GCM format: nonce (12 bytes) | ciphertext | tag (16 bytes)
        var nonce = combined[..12];
        var tag = combined[^16..];
        var ciphertext = combined[12..^16];

        var plaintext = new byte[ciphertext.Length];

        using var aesGcm = new AesGcm(key, 16);
        aesGcm.Decrypt(nonce, ciphertext, tag, plaintext);

        return Encoding.UTF8.GetString(plaintext);
    }

    /// <summary>
    /// Persist credential to auth.json.
    /// </summary>
    private static async Task PersistCredentialAsync(QqCredential credential, CancellationToken ct = default)
    {
        Directory.CreateDirectory(AuthDir);

        var json = JsonSerializer.Serialize(credential, AuthJsonContext.Default.QqCredential);
        await File.WriteAllTextAsync(AuthFilePath, json, ct);
    }

    /// <summary>
    /// Remove the QR code PNG image after successful authorization.
    /// </summary>
    private static void CleanupQrImage(string taskId)
    {
        try
        {
            var imagePath = Path.Combine(Environment.CurrentDirectory, $"qr-{taskId}.png");
            if (File.Exists(imagePath))
            {
                File.Delete(imagePath);
                Console.WriteLine($"Cleaned up QR image: {imagePath}");
            }
        }
        catch (Exception ex)
        {
            // Non-critical; just log
            Console.WriteLine($"Warning: could not clean up QR image: {ex.Message}");
        }
    }
}

#region Request / Response DTOs

internal record CreateBindTaskRequest
{
    public required string Key { get; init; }
}

internal record CreateBindTaskData
{
    [JsonPropertyName("task_id")]
    public required string TaskId { get; init; }
}

internal record PollBindResultRequest
{
    [JsonPropertyName("task_id")]
    public required string TaskId { get; init; }
}

internal record PollBindResultData
{
    [JsonPropertyName("status")]
    public int Status { get; init; }

    [JsonPropertyName("bot_appid")]
    public string? BotAppId { get; init; }

    [JsonPropertyName("bot_encrypt_secret")]
    public string? EncryptSecret { get; init; }

    [JsonPropertyName("user_openid")]
    public string? UserOpenId { get; init; }
}

internal record ApiResponse<TData>
{
    [JsonPropertyName("retcode")]
    public int RetCode { get; init; }

    [JsonPropertyName("data")]
    public TData? Data { get; init; }
}

#endregion

#region JSON Source Generators

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    WriteIndented = true)]
[JsonSerializable(typeof(CreateBindTaskRequest))]
[JsonSerializable(typeof(CreateBindTaskData))]
[JsonSerializable(typeof(PollBindResultRequest))]
[JsonSerializable(typeof(PollBindResultData))]
[JsonSerializable(typeof(ApiResponse<CreateBindTaskData>))]
[JsonSerializable(typeof(ApiResponse<PollBindResultData>))]
[JsonSerializable(typeof(QqCredential))]
internal partial class AuthJsonContext : JsonSerializerContext
{
}

#endregion
