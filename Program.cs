using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using QqPiGateway.Auth;
using QqPiGateway.Gateway;
using QqPiGateway.Pi;
using QqPiGateway.QQ;
using QqPiGateway.QQ.Models;

// ──────────────────────────────────────
// Bootstrap Serilog (before host so early logs are captured)
// ──────────────────────────────────────

var logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
Directory.CreateDirectory(logDir);

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
    .MinimumLevel.Override("Microsoft.Hosting.Lifetime", Serilog.Events.LogEventLevel.Information)
    .WriteTo.Console(
        outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(
        Path.Combine(logDir, "gateway-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 30,
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

// ──────────────────────────────────────
// Phase 1: Get QQ Bot credentials
// ──────────────────────────────────────

Log.Information("QqPiGateway starting");

var credential = await GetCredentialAsync(args);
if (credential is null)
{
    // Error already logged by GetCredentialAsync
    return;
}

// ──────────────────────────────────────
// Phase 2: Build main host with all services
// ──────────────────────────────────────

var builder = Host.CreateDefaultBuilder(args)
    .ConfigureLogging(logging => logging.ClearProviders())
    .UseSerilog();

builder.ConfigureServices((context, services) =>
{
    // HTTP client factory (shared by QQ API, pi RPC)
    services.AddHttpClient();

    // Credential persistence service
    services.AddQrAuth();

    // QQ Bot WebSocket + REST client
    services.AddQqBot(credential);

    // pi RPC bridge
    services.AddPiRpc(context.Configuration);

    // Message router (orchestrator)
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

    Log.CloseAndFlush();
}

// ══════════════════════════════════════
// Local functions
// ══════════════════════════════════════

/// <summary>
/// Get QQ Bot credentials from persisted file, config, or user input.
/// Checks in order:
///   1. ~/.qqpi/auth.json (persisted credential)
///   2. appsettings.json → QQ:AppId + QQ:ClientSecret
///   3. User input at console
/// </summary>
static async Task<QqCredential?> GetCredentialAsync(string[] args)
{
    // Load configuration (same sources as Host.CreateDefaultBuilder)
    var config = new ConfigurationBuilder()
        .SetBasePath(Directory.GetCurrentDirectory())
        .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
        .AddEnvironmentVariables()
        .AddCommandLine(args)
        .Build();

    // Minimal DI for auth service
    var authBuilder = Host.CreateDefaultBuilder(args)
        .ConfigureLogging(logging => logging.ClearProviders())
        .UseSerilog();
    authBuilder.ConfigureServices((_, services) =>
    {
        // No HttpClient needed — QrAuthService just reads/writes files
        services.AddQrAuth();
    });

    using var authHost = authBuilder.Build();
    var authService = authHost.Services.GetRequiredService<QrAuthService>();
    var authLogger = authHost.Services.GetRequiredService<ILogger<Program>>();

    try
    {
        // 1. Try persisted credential file
        var credential = await authService.LoadExistingCredentialAsync(CancellationToken.None);
        if (credential is not null)
        {
            authLogger.LogInformation("Loaded credentials from {Path} for AppId {AppId}",
                "~/.qqpi/auth.json", credential.AppId);
            return credential;
        }

        // 2. Try appsettings.json
        var appId = config["QQ:AppId"]?.Trim();
        var clientSecret = config["QQ:ClientSecret"]?.Trim();

        if (!string.IsNullOrEmpty(appId) && !string.IsNullOrEmpty(clientSecret))
        {
            credential = new QqCredential
            {
                AppId = appId,
                ClientSecret = clientSecret,
                UserOpenId = "(config)"
            };
            await authService.SaveCredentialAsync(credential, CancellationToken.None);
            authLogger.LogInformation("Loaded credentials from appsettings.json for AppId {AppId}", appId);
            return credential;
        }

        // 3. Prompt user for input
        Console.WriteLine();
        Console.WriteLine("╔══════════════════════════════════════════════╗");
        Console.WriteLine("║   QQ Bot 凭据未配置                          ║");
        Console.WriteLine("║                                             ║");
        Console.WriteLine("║  请先在 QQ 开放平台 (https://q.qq.com)      ║");
        Console.WriteLine("║  创建机器人后获得 AppID 和 ClientSecret。    ║");
        Console.WriteLine("╚══════════════════════════════════════════════╝");
        Console.WriteLine();

        Console.Write("请输入 AppID: ");
        var inputAppId = Console.ReadLine()?.Trim();
        Console.Write("请输入 ClientSecret: ");
        var inputSecret = Console.ReadLine()?.Trim();

        if (string.IsNullOrEmpty(inputAppId) || string.IsNullOrEmpty(inputSecret))
        {
            authLogger.LogError("AppID 或 ClientSecret 不能为空");
            return null;
        }

        credential = new QqCredential
        {
            AppId = inputAppId,
            ClientSecret = inputSecret,
            UserOpenId = "(user-input)"
        };

        await authService.SaveCredentialAsync(credential, CancellationToken.None);
        authLogger.LogInformation("Credentials saved to ~/.qqpi/auth.json for AppId {AppId}", inputAppId);
        return credential;
    }
    catch (Exception ex)
    {
        authLogger.LogCritical(ex, "Failed to obtain QQ Bot credentials: {Message}", ex.Message);
        Console.Error.WriteLine($"\nError: failed to obtain credentials: {ex.Message}");
        return null;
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
