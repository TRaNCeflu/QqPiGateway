using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using QqPiGateway.QQ.Models;

namespace QqPiGateway.QQ;

/// <summary>
/// QQ Bot WebSocket client for receiving real-time message events.
/// Manages connection lifecycle: connect → identify → heartbeat → events → reconnect.
/// Events are pushed to a <see cref="Channel{T}"/> for downstream consumption.
/// </summary>
public class QqBotClient : IAsyncDisposable
{
    private readonly QqAuthClient _authClient;
    private readonly QqApiClient _apiClient;
    private readonly ILogger<QqBotClient> _logger;
    private readonly Channel<QqEvent> _eventChannel;

    private const int MsgSendBufferSize = 4096;
    private const int MaxReconnectAttempts = 5;
    private const int HeartbeatAckTimeoutCount = 3;
    private const int IntentGroupMessages = 1 << 25; // 33554432

    // Reconnect backoff: 1s, 2s, 4s, 8s, 16s
    private static readonly TimeSpan BaseReconnectDelay = TimeSpan.FromSeconds(1);

    // Session state
    private string? _sessionId;
    private uint _lastSeq;
    private int _shardId;
    private int _shardCount = 1;
    private string? _gatewayUrl;

    // Heartbeat tracking
    private int _missedHeartbeatAcks;
    private volatile bool _receivedHeartbeatAck = true;

    // Internal state
    private ClientWebSocket? _ws;
    private CancellationTokenSource? _internalCts;
    private Task? _mainLoopTask;
    private bool _disposed;

    // Gateway response for shard info
    private QqGatewayData? _gatewayData;

    /// <summary>
    /// Reader for consuming events from this client.
    /// </summary>
    public ChannelReader<QqEvent> Events => _eventChannel.Reader;

    public QqBotClient(
        QqAuthClient authClient,
        QqApiClient apiClient,
        ILogger<QqBotClient> logger)
    {
        _authClient = authClient;
        _apiClient = apiClient;
        _logger = logger;
        _eventChannel = Channel.CreateUnbounded<QqEvent>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true,
            AllowSynchronousContinuations = false
        });
    }

    /// <summary>
    /// Start the WebSocket client. Connects to the gateway and begins receiving events.
    /// Returns immediately; the connection loop runs in the background.
    /// </summary>
    public async Task StartAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _logger.LogInformation("QqBotClient starting");

        _internalCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var internalCt = _internalCts.Token;

        // Get gateway URL
        _gatewayData = await _apiClient.GetGatewayAsync(internalCt);
        _gatewayUrl = _gatewayData.Url;
        _shardCount = _gatewayData.Shards;

        // Start the main reconnect loop
        _mainLoopTask = RunReconnectLoopAsync(internalCt);
    }

    /// <summary>
    /// Gracefully stop the WebSocket client.
    /// </summary>
    public async Task StopAsync()
    {
        _logger.LogInformation("QqBotClient stopping");

        _internalCts?.Cancel();

        try
        {
            if (_mainLoopTask is not null)
            {
                await _mainLoopTask;
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on cancellation
        }

        _logger.LogInformation("QqBotClient stopped");
    }

    /// <summary>
    /// Main reconnection loop. Runs until cancellation or fatal error.
    /// </summary>
    private async Task RunReconnectLoopAsync(CancellationToken ct)
    {
        var attempt = 0;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                attempt = 0;
                await ConnectAndListenAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (QqConnectionException ex) when (!ex.ShouldReconnect)
            {
                _logger.LogCritical(ex, "Fatal connection error, stopping: {Message}", ex.Message);
                break; // Fatal: do not reconnect
            }
            catch (QqConnectionException ex)
            {
                attempt++;
                if (attempt > MaxReconnectAttempts)
                {
                    _logger.LogError(
                        ex,
                        "Connection failed after {MaxAttempts} attempts, giving up",
                        MaxReconnectAttempts);
                    break;
                }

                var delay = CalculateBackoff(attempt);
                _logger.LogWarning(
                    ex,
                    "WebSocket disconnected (attempt {Attempt}/{MaxAttempts}), reconnecting in {Delay}s",
                    attempt,
                    MaxReconnectAttempts,
                    delay.TotalSeconds);

                try
                {
                    await Task.Delay(delay, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
            }
            catch (QqApiException ex)
            {
                // Token refresh failures or API errors — retry after delay
                attempt++;
                if (attempt > MaxReconnectAttempts)
                {
                    _logger.LogError(
                        ex,
                        "API error after {MaxAttempts} attempts, giving up",
                        MaxReconnectAttempts);
                    break;
                }

                _logger.LogWarning(
                    ex,
                    "API error (attempt {Attempt}/{MaxAttempts}), retrying in 5s",
                    attempt,
                    MaxReconnectAttempts);

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Unexpected errors — log and retry with backoff
                attempt++;
                if (attempt > MaxReconnectAttempts)
                {
                    _logger.LogError(
                        ex,
                        "Unexpected error after {MaxAttempts} attempts, giving up",
                        MaxReconnectAttempts);
                    break;
                }

                var delay = CalculateBackoff(attempt);
                _logger.LogWarning(
                    ex,
                    "Unexpected error (attempt {Attempt}/{MaxAttempts}), retrying in {Delay}s",
                    attempt,
                    MaxReconnectAttempts,
                    delay.TotalSeconds);

                try
                {
                    await Task.Delay(delay, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Connect to the gateway and enter the listen loop.
    /// Returns normally on clean disconnect.
    /// </summary>
    private async Task ConnectAndListenAsync(CancellationToken ct)
    {
        // Ensure token is fresh before connecting
        var token = await _authClient.GetAccessTokenAsync(ct);

        // Create and connect WebSocket
        _ws?.Dispose();
        _ws = new ClientWebSocket();
        _ws.Options.KeepAliveInterval = TimeSpan.Zero; // We handle keepalive ourselves

        var wsUri = new Uri(_gatewayUrl!);

        _logger.LogInformation("Connecting to WebSocket gateway: {Url}", wsUri);
        await _ws.ConnectAsync(wsUri, ct);
        _logger.LogInformation("WebSocket connected");

        // Wait for HELLO
        var helloFrame = await ReceiveAndParseFrameAsync(_ws, ct);
        if (helloFrame is null || helloFrame.Op != (int)QqOpCode.Hello)
        {
            throw new QqConnectionException("Did not receive HELLO frame", true);
        }

        var helloData = JsonSerializer.Deserialize(
            helloFrame.D?.GetRawText() ?? "{}",
            QqJsonContext.Default.QqHelloData);
        var heartbeatInterval = helloData?.HeartbeatInterval ?? 30000;

        _logger.LogDebug("Received HELLO, heartbeat interval: {Interval}ms", heartbeatInterval);

        // IDENTIFY or RESUME
        if (!string.IsNullOrEmpty(_sessionId))
        {
            await SendResumeAsync(_ws, token, ct);
            _logger.LogInformation("Sent RESUME for session {SessionId}", _sessionId);
        }
        else
        {
            await SendIdentifyAsync(_ws, token, ct);
            _logger.LogInformation("Sent IDENTIFY");
        }

        // Enter listen loop with heartbeat timer
        await ListenLoopAsync(_ws, heartbeatInterval, ct);
    }

    /// <summary>
    /// Listen for events, send heartbeats, and handle WebSocket closure.
    /// </summary>
    private async Task ListenLoopAsync(ClientWebSocket ws, int heartbeatIntervalMs, CancellationToken ct)
    {
        var heartbeatInterval = TimeSpan.FromMilliseconds(heartbeatIntervalMs);

        // Start heartbeat task
        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeatTask = HeartbeatLoopAsync(ws, heartbeatInterval, heartbeatCts.Token);

        try
        {
            // Main receive loop
            var buffer = new byte[MsgSendBufferSize];
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var frame = await ReceiveAndParseFrameAsync(ws, ct);

                if (frame is null)
                {
                    // Connection closed
                    break;
                }

                await HandleFrameAsync(frame, heartbeatCts.Token);
            }
        }
        catch (WebSocketException ex)
        {
            _logger.LogWarning(ex, "WebSocket error during listen loop");
            throw new QqConnectionException($"WebSocket error: {ex.Message}", true, inner: ex);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Graceful shutdown
        }
        finally
        {
            // Stop heartbeat
            await heartbeatCts.CancelAsync();
            try { await heartbeatTask; } catch (OperationCanceledException) { }

            // Close WebSocket gracefully if still open
            await CloseWebSocketAsync(ws);
        }
    }

    /// <summary>
    /// Receive a single frame from WebSocket and parse as QqEvent.
    /// Returns null if the connection is closed.
    /// </summary>
    private async Task<QqEvent?> ReceiveAndParseFrameAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[MsgSendBufferSize];
        var totalMessage = new StringBuilder();

        WebSocketReceiveResult result;
        do
        {
            result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                var closeCode = (int?)result.CloseStatus;
                _logger.LogWarning("WebSocket closed by server: {Status}({Code}) {Description}",
                    result.CloseStatus, closeCode, result.CloseStatusDescription);

                await OnWebSocketClosed(ws, closeCode, result.CloseStatusDescription);
                return null;
            }

            totalMessage.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));

        } while (!result.EndOfMessage);

        var json = totalMessage.ToString();

        // Parse frame as QqEvent
        try
        {
            var frame = JsonSerializer.Deserialize(json, QqJsonContext.Default.QqEvent);
            return frame;
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Failed to parse WebSocket frame as JSON: {Json}", json);
            return null; // Skip malformed frames
        }
    }

    /// <summary>
    /// Handle a single WebSocket frame based on its opcode.
    /// </summary>
    private async Task HandleFrameAsync(QqEvent frame, CancellationToken ct)
    {
        switch ((QqOpCode)frame.Op)
        {
            case QqOpCode.Dispatch:
                await HandleDispatchAsync(frame);
                break;

            case QqOpCode.HeartbeatAck:
                _receivedHeartbeatAck = true;
                _missedHeartbeatAcks = 0;
                _logger.LogTrace("Heartbeat ACK received");
                break;

            case QqOpCode.Reconnect:
                _logger.LogWarning("Received RECONNECT (op 7) from server, will reconnect");
                // Save session_id for resume
                await CloseWebSocketAsync(_ws!);
                throw new QqConnectionException("Server requested reconnect", true);

            case QqOpCode.InvalidSession:
                _logger.LogWarning("Received INVALID_SESSION (op 9), clearing session");
                _sessionId = null;
                _lastSeq = 0;
                await CloseWebSocketAsync(_ws!);
                throw new QqConnectionException("Session invalidated by server", true);

            case QqOpCode.Hello:
                _logger.LogDebug("Received duplicate HELLO, ignoring");
                break;

            default:
                _logger.LogTrace("Received unhandled opcode {Op}", frame.Op);
                break;
        }
    }

    /// <summary>
    /// Handle a DISPATCH event (op 0).
    /// </summary>
    private async Task HandleDispatchAsync(QqEvent frame)
    {
        var eventType = frame.T ?? "UNKNOWN";

        // Update sequence number
        if (frame.S.HasValue && frame.S.Value > 0)
        {
            _lastSeq = frame.S.Value;
        }

        switch (eventType)
        {
            case "READY":
                var readyData = JsonSerializer.Deserialize(
                    frame.D?.GetRawText() ?? "{}",
                    QqJsonContext.Default.QqReadyData);

                if (readyData is not null)
                {
                    _sessionId = readyData.SessionId;
                    _shardId = readyData.Shard?[0] ?? 0;
                    _logger.LogInformation(
                        "READY received — session: {SessionId}, user: {UserId}",
                        _sessionId,
                        readyData.User.Id);
                }
                break;

            case "RESUMED":
                _logger.LogInformation("RESUMED — session {SessionId} restored", _sessionId);
                break;

            case "C2C_MESSAGE_CREATE":
            case "GROUP_AT_MESSAGE_CREATE":
                var payload = JsonSerializer.Deserialize(
                    frame.D?.GetRawText() ?? "{}",
                    QqJsonContext.Default.QqMessagePayload);

                if (payload is not null)
                {
                    _logger.LogDebug(
                        "Received {EventType} from {Author} (groupId: {GroupId}): {ContentPreview}",
                        eventType,
                        payload.Author.Username ?? payload.Author.Id,
                        payload.GroupId ?? "(none)",
                        TruncateContent(payload.Content, 50));

                    // Write to channel for downstream consumers
                    await _eventChannel.Writer.WriteAsync(frame, CancellationToken.None);
                }
                break;

            default:
                _logger.LogTrace("DISPATCH: {Type} (seq: {Seq})", eventType, _lastSeq);
                break;
        }
    }

    /// <summary>
    /// Handle WebSocket close by classifying the close code.
    /// Throws QqConnectionException with appropriate reconnect flag.
    /// </summary>
    private Task OnWebSocketClosed(ClientWebSocket ws, int? closeCode, string? description)
    {
        switch (closeCode)
        {
            // Fatal: bot offline or banned
            case 4914:
                _logger.LogCritical("Bot has been taken offline (close code 4914)");
                throw new QqConnectionException("Bot has been taken offline", false, closeCode);

            case 4915:
                _logger.LogCritical("Bot has been banned (close code 4915)");
                throw new QqConnectionException("Bot has been banned", false, closeCode);

            // Authentication failure: refresh token and retry
            case 4004:
                _logger.LogWarning("Authentication failed (close code 4004), will refresh token");
                throw new QqConnectionException("Authentication failed, token may be invalid", true, closeCode);

            // Session invalid: clear session, re-IDENTIFY
            case 4006:
                _logger.LogWarning("Session no longer valid (close code 4006), clearing session");
                _sessionId = null;
                _lastSeq = 0;
                throw new QqConnectionException("Session invalid", true, closeCode);

            case 4007:
                _logger.LogWarning("Invalid sequence (close code 4007), clearing sequence");
                _lastSeq = 0;
                _sessionId = null;
                throw new QqConnectionException("Invalid sequence", true, closeCode);

            case 4009:
                _logger.LogWarning("Session timeout (close code 4009), clearing session");
                _sessionId = null;
                _lastSeq = 0;
                throw new QqConnectionException("Session timed out", true, closeCode);

            // Rate limited: retry with backoff
            case 4008:
                _logger.LogWarning("Rate limited (close code 4008), retrying");
                throw new QqConnectionException("Rate limited by server", true, closeCode);

            // Everything else: retry with resume
            default:
                if (closeCode.HasValue)
                {
                    _logger.LogWarning(
                        "WebSocket closed with code {Code}: {Desc}, will reconnect",
                        closeCode,
                        description ?? "(no description)");
                }
                else
                {
                    _logger.LogWarning("WebSocket closed without close code, will reconnect");
                }
                throw new QqConnectionException("WebSocket disconnected", true, closeCode);
        }
    }

    /// <summary>
    /// Send IDENTIFY frame (op 2) with bot token and intents.
    /// </summary>
    private async Task SendIdentifyAsync(ClientWebSocket ws, string token, CancellationToken ct)
    {
        // Use Dictionary for properties because field names start with $ (invalid in C# anonymous types)
        var properties = new Dictionary<string, object>
        {
            ["$os"] = Environment.OSVersion.Platform.ToString().ToLowerInvariant(),
            ["$browser"] = "qqpi",
            ["$device"] = "qqpi"
        };

        var d = new Dictionary<string, object>
        {
            ["token"] = $"QQBot {token}",
            ["intents"] = IntentGroupMessages,
            ["shard"] = new[] { 0, _shardCount },
            ["properties"] = properties
        };

        var identifyPayload = new Dictionary<string, object>
        {
            ["op"] = (int)QqOpCode.Identify,
            ["d"] = d
        };

        var json = JsonSerializer.Serialize(identifyPayload);
        await SendTextAsync(ws, json, ct);
    }

    /// <summary>
    /// Send RESUME frame (op 6) with session_id and last sequence.
    /// Note: RESUME uses raw access_token without the "QQBot " prefix.
    /// </summary>
    private async Task SendResumeAsync(ClientWebSocket ws, string token, CancellationToken ct)
    {
        var resumePayload = new
        {
            op = (int)QqOpCode.Resume,
            d = new
            {
                token,         // Raw token (no "QQBot " prefix for RESUME)
                session_id = _sessionId,
                seq = _lastSeq
            }
        };

        var json = JsonSerializer.Serialize(resumePayload);
        await SendTextAsync(ws, json, ct);
    }

    /// <summary>
    /// Send a HEARTBEAT frame (op 1).
    /// </summary>
    private async Task SendHeartbeatAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var heartbeatPayload = new
        {
            op = (int)QqOpCode.Heartbeat,
            d = _lastSeq // 0 if no events received yet
        };

        var json = JsonSerializer.Serialize(heartbeatPayload);

        try
        {
            await SendTextAsync(ws, json, ct);
        }
        catch (WebSocketException ex)
        {
            _logger.LogWarning(ex, "Failed to send heartbeat");
            throw new QqConnectionException("Heartbeat send failed", true, inner: ex);
        }
    }

    /// <summary>
    /// Background heartbeat loop. Sends heartbeats at the configured interval.
    /// </summary>
    private async Task HeartbeatLoopAsync(ClientWebSocket ws, TimeSpan interval, CancellationToken ct)
    {
        _logger.LogDebug("Heartbeat loop started, interval: {Interval}s", interval.TotalSeconds);

        // First heartbeat: send immediately after connection
        _receivedHeartbeatAck = true;
        _missedHeartbeatAcks = 0;

        try
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                await Task.Delay(interval, ct);

                // Check if we missed too many ACKs
                if (!_receivedHeartbeatAck)
                {
                    _missedHeartbeatAcks++;
                    _logger.LogWarning(
                        "Missed heartbeat ACK #{Missed}/{Max}",
                        _missedHeartbeatAcks,
                        HeartbeatAckTimeoutCount);

                    if (_missedHeartbeatAcks >= HeartbeatAckTimeoutCount)
                    {
                        _logger.LogError(
                            "Missed {Count} heartbeat ACKs, triggering reconnect",
                            HeartbeatAckTimeoutCount);
                        throw new QqConnectionException("Heartbeat timeout", true);
                    }
                }

                _receivedHeartbeatAck = false;
                _logger.LogTrace("Sending heartbeat (seq: {Seq})", _lastSeq);
                await SendHeartbeatAsync(ws, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal stop
        }

        _logger.LogDebug("Heartbeat loop stopped");
    }

    /// <summary>
    /// Send a UTF-8 text message over WebSocket.
    /// </summary>
    private static async Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var segment = new ArraySegment<byte>(bytes);
        await ws.SendAsync(segment, WebSocketMessageType.Text, true, ct);
    }

    /// <summary>
    /// Close the WebSocket gracefully.
    /// </summary>
    private static async Task CloseWebSocketAsync(ClientWebSocket? ws)
    {
        if (ws is null || ws.State != WebSocketState.Open && ws.State != WebSocketState.CloseReceived)
        {
            ws?.Dispose();
            return;
        }

        try
        {
            using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Shutdown", closeCts.Token);
        }
        catch
        {
            // Ignore close errors — we're shutting down
        }
        finally
        {
            ws.Dispose();
        }
    }

    /// <summary>
    /// Calculate exponential backoff delay for reconnection.
    /// 1s → 2s → 4s → 8s → 16s
    /// </summary>
    private static TimeSpan CalculateBackoff(int attempt)
    {
        var seconds = (int)(BaseReconnectDelay.TotalSeconds * Math.Pow(2, attempt - 1));
        return TimeSpan.FromSeconds(Math.Min(seconds, 16));
    }

    /// <summary>
    /// Truncate content for logging purposes.
    /// </summary>
    private static string TruncateContent(string? content, int maxLength)
    {
        if (string.IsNullOrEmpty(content)) return "(empty)";
        return content.Length <= maxLength
            ? content.Replace("\n", "\\n")
            : content[..maxLength].Replace("\n", "\\n") + "...";
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        await StopAsync();
        _internalCts?.Dispose();
        _ws?.Dispose();
        GC.SuppressFinalize(this);
    }
}
