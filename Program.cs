using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QqPiGateway.Auth;
using QqPiGateway.QQ;

var builder = Host.CreateDefaultBuilder(args);

builder.ConfigureServices((context, services) =>
{
    // HTTP client for QQ API calls and QR auth
    services.AddHttpClient();

    // QR authorization service (Step 1)
    services.AddQrAuth();
});

var host = builder.Build();

var authService = host.Services.GetRequiredService<QrAuthService>();
var logger = host.Services.GetRequiredService<ILogger<Program>>();
var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    logger.LogInformation("Shutdown requested");
    cts.Cancel();
};

try
{
    // Step 1: Get QQ Bot credentials (from persisted file or QR auth)
    var credential = await authService.LoadExistingCredentialAsync(cts.Token);

    if (credential is not null)
    {
        logger.LogInformation("Existing credentials found for AppId {AppId}, skipping QR auth", credential.AppId);
    }
    else
    {
        logger.LogInformation("No existing credentials found. Starting QR authorization flow...");
        credential = await authService.AuthorizeAsync(cts.Token);
        logger.LogInformation("QR authorization successful! AppId: {AppId}", credential.AppId);
    }

    // Step 2: Build service provider with QQ Bot services
    // Register QQ services with the obtained credential
    var serviceCollection = new ServiceCollection();
    serviceCollection.AddHttpClient();
    serviceCollection.AddLogging(configure =>
    {
        configure.AddConsole();
        configure.SetMinimumLevel(LogLevel.Information);
    });
    serviceCollection.AddQqBot(credential);

    var qqServiceProvider = serviceCollection.BuildServiceProvider();

    // Get services
    var authClient = qqServiceProvider.GetRequiredService<QqAuthClient>();
    var botClient = qqServiceProvider.GetRequiredService<QqBotClient>();
    var apiClient = qqServiceProvider.GetRequiredService<QqApiClient>();
    var qqLogger = qqServiceProvider.GetRequiredService<ILogger<Program>>();

    // Start token refresh background loop
    var tokenRefreshTask = Task.Run(() => authClient.RunRefreshLoopAsync(cts.Token), cts.Token);

    // Start WebSocket client
    await botClient.StartAsync(cts.Token);
    logger.LogInformation("QQ Bot WebSocket client started");

    // Consume events from the channel
    var eventConsumerTask = ConsumeEventsAsync(botClient, apiClient, qqLogger, cts.Token);

    logger.LogInformation("Gateway ready. Press Ctrl+C to exit.");

    // Wait for tasks to complete (or cancellation)
    await Task.WhenAny(
        tokenRefreshTask,
        eventConsumerTask,
        Task.Delay(Timeout.Infinite, cts.Token));
}
catch (OperationCanceledException) when (cts.Token.IsCancellationRequested)
{
    logger.LogInformation("Gateway shutting down gracefully");
}
catch (QrAuthException ex)
{
    logger.LogCritical(ex, "QR authorization failed: {Message}", ex.Message);
    Console.Error.WriteLine($"\nError: QR authorization failed: {ex.Message}");
    Environment.ExitCode = 1;
}
catch (Exception ex)
{
    logger.LogCritical(ex, "Unexpected error during startup: {Message}", ex.Message);
    Console.Error.WriteLine($"\nUnexpected error: {ex.Message}");
    Environment.ExitCode = 1;
}

/// <summary>
/// Consume events from QqBotClient's event channel and handle messages.
/// </summary>
static async Task ConsumeEventsAsync(
    QqBotClient botClient,
    QqApiClient apiClient,
    ILogger<Program> logger,
    CancellationToken ct)
{
    try
    {
        await foreach (var evt in botClient.Events.ReadAllAsync(ct))
        {
            // Parse the event type from the frame
            var eventType = evt.T ?? "UNKNOWN";

            switch (eventType)
            {
                case "C2C_MESSAGE_CREATE":
                    var c2cPayload = System.Text.Json.JsonSerializer.Deserialize(
                        evt.D?.GetRawText() ?? "{}",
                        QqJsonContext.Default.QqMessagePayload);

                    if (c2cPayload is not null)
                    {
                        logger.LogInformation(
                            "C2C message from {Author}: {Content}",
                            c2cPayload.Author.Username ?? c2cPayload.Author.Id,
                            TruncateContent(c2cPayload.Content, 100));

                        // Echo the message back (placeholder — Step 3/4 will handle this)
                        await EchoReplyAsync(apiClient, null, c2cPayload, logger, ct);
                    }
                    break;

                case "GROUP_AT_MESSAGE_CREATE":
                    var groupPayload = System.Text.Json.JsonSerializer.Deserialize(
                        evt.D?.GetRawText() ?? "{}",
                        QqJsonContext.Default.QqMessagePayload);

                    if (groupPayload is not null)
                    {
                        logger.LogInformation(
                            "Group @ message from {Author} in group {GroupId}: {Content}",
                            groupPayload.Author.Username ?? groupPayload.Author.Id,
                            groupPayload.GroupId,
                            TruncateContent(groupPayload.Content, 100));

                        // Echo the message back (placeholder — Step 3/4 will handle this)
                        await EchoReplyAsync(apiClient, groupPayload.GroupId, groupPayload, logger, ct);
                    }
                    break;

                default:
                    logger.LogTrace("Unhandled event type: {Type}", eventType);
                    break;
            }
        }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
        // Graceful shutdown
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Error consuming events from bot client");
    }
}

/// <summary>
/// Placeholder echo reply for testing purposes.
/// Sends a simple acknowledgment back to the user/group.
/// </summary>
static async Task EchoReplyAsync(
    QqApiClient apiClient,
    string? groupId,
    QqPiGateway.QQ.Models.QqMessagePayload message,
    ILogger<Program> logger,
    CancellationToken ct)
{
    try
    {
        var replyContent = $"收到你的消息: {(message.Content ?? "(空消息)")}";

        if (!string.IsNullOrEmpty(groupId))
        {
            // Group reply
            await apiClient.SendGroupMessageAsync(groupId, replyContent, message.Id, ct);
            logger.LogDebug("Echo reply sent to group {GroupId}", groupId);
        }
        else if (!string.IsNullOrEmpty(message.Author?.Id))
        {
            // C2C reply
            await apiClient.SendC2CMessageAsync(message.Author.Id, replyContent, message.Id, ct);
            logger.LogDebug("Echo reply sent to user {UserId}", message.Author.Id);
        }
    }
    catch (QqApiException ex)
    {
        logger.LogWarning(ex, "Failed to send echo reply (non-fatal)");
    }
}

/// <summary>
/// Truncate content for logging purposes.
/// </summary>
static string TruncateContent(string? content, int maxLength)
{
    if (string.IsNullOrEmpty(content)) return "(empty)";
    return content.Length <= maxLength
        ? content.Replace("\n", "\\n")
        : content[..maxLength].Replace("\n", "\\n") + "...";
}
