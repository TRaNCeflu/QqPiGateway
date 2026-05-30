using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QqPiGateway.Auth;
using QqPiGateway.Gateway;
using QqPiGateway.Pi;
using QqPiGateway.QQ;
using QqPiGateway.QQ.Models;

// ──────────────────────────────────────
// Phase 1: Get QQ Bot credentials (from persisted file or QR auth)
// ──────────────────────────────────────

var credential = await GetCredentialAsync(args);
if (credential is null)
{
    // Error already logged by GetCredentialAsync
    return;
}

// ──────────────────────────────────────
// Phase 2: Build main host with all services
// ──────────────────────────────────────

var builder = Host.CreateDefaultBuilder(args);

builder.ConfigureServices((context, services) =>
{
    // HTTP client factory (shared by QQ API, QR auth)
    services.AddHttpClient();

    // Step 1: QR authorization (for credential persistence)
    services.AddQrAuth();

    // Step 2: QQ Bot WebSocket + REST client
    services.AddQqBot(credential);

    // Step 3: pi RPC bridge
    services.AddPiRpc(context.Configuration);

    // Step 4: Message router (orchestrator)
    services.AddSingleton<MessageRouter>();
});

var host = builder.Build();

var logger = host.Services.GetRequiredService<ILogger<Program>>();
var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    logger.LogInformation("Shutdown requested");
    cts.Cancel();
};

QqBotClient? botClient = null;

try
{
    // ──────────────────────────────────────
    // Phase 3: Start services
    // ──────────────────────────────────────

    // Token refresh background loop
    var authClient = host.Services.GetRequiredService<QqAuthClient>();
    var tokenRefreshTask = Task.Run(() => authClient.RunRefreshLoopAsync(cts.Token), cts.Token);

    // WebSocket client
    botClient = host.Services.GetRequiredService<QqBotClient>();
    await botClient.StartAsync(cts.Token);
    logger.LogInformation("QQ Bot WebSocket client started");

    // Message router (consumes events from bot channel)
    var router = host.Services.GetRequiredService<MessageRouter>();
    var eventConsumerTask = ConsumeEventsAsync(botClient, router, logger, cts.Token);

    logger.LogInformation("Gateway ready. Press Ctrl+C to exit.");

    // Wait for any task to complete (or cancellation)
    await Task.WhenAny(
        tokenRefreshTask,
        eventConsumerTask,
        Task.Delay(Timeout.Infinite, cts.Token));
}
catch (OperationCanceledException) when (cts.Token.IsCancellationRequested)
{
    logger.LogInformation("Gateway shutting down gracefully");
}
catch (Exception ex)
{
    logger.LogCritical(ex, "Fatal error during gateway operation: {Message}", ex.Message);
    Console.Error.WriteLine($"\nFatal error: {ex.Message}");
    Environment.ExitCode = 1;
}
finally
{
    // Cleanup
    if (botClient is not null)
    {
        logger.LogInformation("Stopping WebSocket client...");
        await botClient.StopAsync();
    }

    // Allow log messages to flush
    await Task.Delay(TimeSpan.FromMilliseconds(500), CancellationToken.None);
}

// ══════════════════════════════════════
// Local functions
// ══════════════════════════════════════

/// <summary>
/// Get QQ Bot credentials from persisted file or run QR auth flow.
/// </summary>
static async Task<QqCredential?> GetCredentialAsync(string[] args)
{
    // Minimal DI for auth service
    var authBuilder = Host.CreateDefaultBuilder(args);
    authBuilder.ConfigureServices((context, services) =>
    {
        services.AddHttpClient();
        services.AddQrAuth();
    });

    var authHost = authBuilder.Build();
    var authService = authHost.Services.GetRequiredService<QrAuthService>();
    var authLogger = authHost.Services.GetRequiredService<ILogger<Program>>();

    try
    {
        var credential = await authService.LoadExistingCredentialAsync(CancellationToken.None);

        if (credential is not null)
        {
            authLogger.LogInformation("Existing credentials found for AppId {AppId}, skipping QR auth", credential.AppId);
            return credential;
        }

        authLogger.LogInformation("No existing credentials found. Starting QR authorization flow...");
        credential = await authService.AuthorizeAsync(CancellationToken.None);
        authLogger.LogInformation("QR authorization successful! AppId: {AppId}", credential.AppId);
        return credential;
    }
    catch (QrAuthException ex)
    {
        authLogger.LogCritical(ex, "QR authorization failed: {Message}", ex.Message);
        Console.Error.WriteLine($"\nError: QR authorization failed: {ex.Message}");
        return null;
    }
    finally
    {
        await authHost.StopAsync(CancellationToken.None);
        authHost.Dispose();
    }
}

/// <summary>
/// Consume events from QqBotClient's event channel and route them.
/// </summary>
static async Task ConsumeEventsAsync(
    QqBotClient botClient,
    MessageRouter router,
    ILogger<Program> logger,
    CancellationToken ct)
{
    try
    {
        await foreach (var evt in botClient.Events.ReadAllAsync(ct))
        {
            var eventType = evt.T ?? "UNKNOWN";

            QqMessagePayload? payload = null;

            switch (eventType)
            {
                case "C2C_MESSAGE_CREATE":
                case "GROUP_AT_MESSAGE_CREATE":
                    payload = JsonSerializer.Deserialize(
                        evt.D?.GetRawText() ?? "{}",
                        QqJsonContext.Default.QqMessagePayload);

                    if (payload is not null)
                    {
                        logger.LogInformation(
                            "Received {EventType} from {User} ({GroupPreview})",
                            eventType,
                            payload.Author?.Username ?? "?",
                            string.IsNullOrEmpty(payload.GroupId) ? "C2C" : $"group:{payload.GroupId}");

                        // Route to pi and send reply
                        await router.RouteMessageAsync(eventType, payload, evt.Id, ct);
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
