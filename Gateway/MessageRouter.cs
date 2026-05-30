using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QqPiGateway.Pi;
using QqPiGateway.Pi.Models;
using QqPiGateway.QQ;
using QqPiGateway.QQ.Models;

namespace QqPiGateway.Gateway;

/// <summary>
/// Routes incoming QQ messages to pi RPC and sends responses back.
/// Acts as the central orchestrator connecting QQ Bot events with pi processing.
/// </summary>
public class MessageRouter
{
    private readonly PiRpcSessionManager _piSessionManager;
    private readonly QqApiClient _apiClient;
    private readonly ILogger<MessageRouter> _logger;

    private readonly PiRpcOptions _options;

    private const string TimeoutReply = "抱歉，请求超时了。请简化问题后重试，或稍后再试。";
    private const string ErrorReply = "处理时遇到错误，请稍后重试。";

    private const string HelpText =
        "📋 可用命令\n\n" +
        "/help      — 显示此帮助\n" +
        "/model     — 查看当前模型\n" +
        "/model <名称> — 切换模型\n" +
        "/new       — 重置会话，开始新对话\n" +
        "/status    — 查看运行状态\n" +
        "/ping      — 连通性测试\n\n" +
        "其他消息直接发送给 AI 处理。";

    public MessageRouter(
        PiRpcSessionManager piSessionManager,
        QqApiClient apiClient,
        ILogger<MessageRouter> logger,
        IOptions<PiRpcOptions> options)
    {
        _piSessionManager = piSessionManager;
        _apiClient = apiClient;
        _logger = logger;
        _options = options.Value;
    }

    /// <summary>
    /// Process a single QQ message event: route to pi and send reply.
    /// </summary>
    /// <param name="eventType">Event type string (C2C_MESSAGE_CREATE or GROUP_AT_MESSAGE_CREATE).</param>
    /// <param name="payload">Parsed message payload.</param>
    /// <param name="correlationId">Optional correlation ID for logging.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task RouteMessageAsync(
        string eventType,
        QqMessagePayload payload,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var messageId = payload.Id;
        var userId = payload.Author?.Id ?? "unknown";
        var username = payload.Author?.Username ?? userId;
        var groupId = payload.GroupId;
        var content = payload.Content ?? string.Empty;

        using var scope = _logger.BeginScope(new Dictionary<string, object>
        {
            ["MessageId"] = messageId,
            ["UserId"] = userId,
            ["GroupId"] = groupId ?? "(none)",
            ["EventType"] = eventType,
            ["CorrelationId"] = correlationId ?? messageId
        });

        _logger.LogInformation(
            "Routing {EventType} from {User} (length: {CharCount} chars)",
            eventType,
            username,
            content.Length);

        var startTime = DateTimeOffset.UtcNow;

        try
        {
            // Check for built-in commands before routing to pi
            if (content.StartsWith('/'))
            {
                var handled = await HandleCommandAsync(eventType, payload, content, ct);
                if (handled)
                    return;
            }

            // Send typing indicator (C2C only) to show "对方正在输入..."
            if (!string.IsNullOrEmpty(userId) && string.IsNullOrEmpty(groupId))
            {
                // Fire-and-forget typing indicator
#pragma warning disable CS4014
                Task.Run(() => SendTypingIndicatorBestEffortAsync(userId, messageId, ct), CancellationToken.None);
#pragma warning restore CS4014
            }

            // Route to pi via session manager, monitoring stalls to send progress updates
            var piTask = _piSessionManager.SendMessageAsync(
                content, groupId, userId, ct);

            var progressMessages = new (TimeSpan, string)[]
            {
                (TimeSpan.FromSeconds(5),  "🤔 正在思考..."),
                (TimeSpan.FromSeconds(15), "✍️ 即将生成回复..."),
                (TimeSpan.FromSeconds(25), "⏳ 还在处理中，请稍等..."),
            };
            var response = await AwaitWithProgressAsync(
                piTask, progressMessages,
                // Progress messages must NOT include replyToMsgId, otherwise
                // QQ Bot dedup (code 40054005) rejects the final pi response
                // as a duplicate since both use the same original message ID.
                (msg) => SendProgressReplyAsync(eventType, payload, msg, ct),
                ct, startTime);

            var elapsed = DateTimeOffset.UtcNow - startTime;

            if (response.TimedOut)
            {
                _logger.LogWarning(
                    "PI response timed out after {DurationMs}ms, sending timeout reply",
                    (long)elapsed.TotalMilliseconds);

                await SendReplyAsync(eventType, payload, TimeoutReply, ct);
            }
            else if (string.IsNullOrWhiteSpace(response.Text))
            {
                _logger.LogWarning(
                    "PI returned empty response after {DurationMs}ms",
                    (long)elapsed.TotalMilliseconds);

                await SendReplyAsync(eventType, payload, ErrorReply, ct);
            }
            else
            {
                _logger.LogInformation(
                    "PI responded in {DurationMs}ms ({CharCount} chars, {ChunkCount} chunks)",
                    (long)elapsed.TotalMilliseconds,
                    response.Text.Length,
                    response.ChunkCount);

                await SendReplyAsync(eventType, payload, response.Text, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _logger.LogInformation("Message routing cancelled for {MessageId}", messageId);
        }
        catch (PiRpcException ex)
        {
            _logger.LogError(ex, "PI RPC error routing message {MessageId}: {Error}", messageId, ex.Message);
            await SendReplyAsync(eventType, payload, ErrorReply, ct);
        }
        catch (QqApiException ex)
        {
            if (ex.HttpStatusCode != 0) // Network errors don't have HTTP status
            {
                _logger.LogError(ex, "API error sending reply for {MessageId}: {StatusCode}", messageId, ex.HttpStatusCode);
            }
            else
            {
                _logger.LogWarning(ex, "Failed to send reply for {MessageId} (non-fatal)", messageId);
            }
        }
    }

    /// <summary>
    /// Await a pi response task while monitoring for stalls.
    /// Comfort messages are sent at defined intervals relative to the
    /// request start time, so previous requests' pi activity doesn't
    /// cause early progress firings on the current request.
    /// </summary>
    private async Task<PiRpcResponse> AwaitWithProgressAsync(
        Task<PiRpcResponse> piTask,
        (TimeSpan Delay, string Message)[] progressStages,
        Func<string, Task> onProgress,
        CancellationToken ct,
        DateTimeOffset requestStartTime)
    {
        var nextStageIndex = 0;

        while (!ct.IsCancellationRequested)
        {
            // Compute time since last pi activity, using the request start
            // time as a floor.  This prevents stale _lastActivityTicks from
            // a previous request causing progress messages to fire too early.
            var lastActivityTicks = _piSessionManager.LastActivityTicks;
            var lastEventTime = lastActivityTicks != 0
                ? new DateTimeOffset(lastActivityTicks, TimeSpan.Zero)
                : requestStartTime;
            var inactiveFrom = lastEventTime > requestStartTime
                ? lastEventTime
                : requestStartTime;
            var inactiveDuration = DateTimeOffset.UtcNow - inactiveFrom;

            // Determine how long to wait for the next stage
            TimeSpan delay;
            if (nextStageIndex < progressStages.Length)
            {
                var next = progressStages[nextStageIndex];
                delay = inactiveDuration < next.Delay
                    ? next.Delay - inactiveDuration
                    : TimeSpan.Zero;
            }
            else
            {
                // No more stages — check every 15s
                delay = TimeSpan.FromSeconds(15);
            }

            if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;

            var completed = await Task.WhenAny(piTask, Task.Delay(delay, ct));

            if (completed == piTask)
            {
                return await piTask;
            }

            // Check if we should send the next progress message
            inactiveDuration = DateTimeOffset.UtcNow - inactiveFrom;
            while (nextStageIndex < progressStages.Length
                   && inactiveDuration >= progressStages[nextStageIndex].Delay)
            {
                await onProgress(progressStages[nextStageIndex].Message);
                nextStageIndex++;
            }
        }

        ct.ThrowIfCancellationRequested();
        return await piTask;
    }

    /// <summary>
    /// Fire-and-forget the typing indicator. Failures are silently ignored.
    /// </summary>
    private async Task SendTypingIndicatorBestEffortAsync(
        string userId, string? messageId, CancellationToken ct)
    {
        try
        {
            await _apiClient.SendTypingIndicatorAsync(userId, messageId, ct);
        }
        catch
        {
            // Best-effort — typing indicator is purely cosmetic
        }
    }

    /// <summary>
    /// Handle a built-in command. Returns true if the command was handled.
    /// All / commands are intercepted locally — unknown ones show usage.
    /// </summary>
    private async Task<bool> HandleCommandAsync(
        string eventType,
        QqMessagePayload payload,
        string content,
        CancellationToken ct)
    {
        var parts = content.Split(' ', 2, StringSplitOptions.TrimEntries);
        var command = parts[0].ToLowerInvariant();

        switch (command)
        {
            case "/help":
                await SendReplyAsync(eventType, payload, HelpText, ct);
                return true;

            case "/new":
                await _piSessionManager.NewSessionAsync(ct);
                await SendReplyAsync(eventType, payload,
                    "✅ 会话已重置，开始新的对话。", ct);
                return true;

            case "/model":
                if (parts.Length == 1)
                {
                    var model = $"{_piSessionManager.CurrentProvider}/{_piSessionManager.CurrentModel}";
                    await SendReplyAsync(eventType, payload,
                        $"当前模型: {model}\n\n" +
                        $"可用模型:\n" +
                        $"- deepseek/deepseek-v4-flash\n" +
                        $"- deepseek/deepseek-v4-pro\n\n" +
                        $"使用 /model &lt;provider/model&gt; 切换模型", ct);
                }
                else
                {
                    var modelArg = parts[1];
                    var slashIdx = modelArg.IndexOf('/');
                    string provider, model;

                    if (slashIdx > 0)
                    {
                        provider = modelArg[..slashIdx];
                        model = modelArg[(slashIdx + 1)..];
                    }
                    else
                    {
                        provider = _piSessionManager.CurrentProvider;
                        model = modelArg;
                    }

                    await _piSessionManager.SetModelAndRestartAsync(provider, model, ct);
                    await SendReplyAsync(eventType, payload,
                        $"✅ 模型已切换至 {provider}/{model}，下一条消息生效（同一会话内）", ct);
                }
                return true;

            case "/status":
                {
                    var sb = new System.Text.StringBuilder();
                    sb.AppendLine("📊 运行状态");
                    sb.AppendLine();
                    sb.AppendLine($"模型: {_piSessionManager.CurrentProvider}/{_piSessionManager.CurrentModel}");
                    sb.AppendLine($"活跃会话: {_piSessionManager.ActiveSessionCount}");
                    sb.AppendLine($"超时: {_options.TimeoutSeconds}s / 长任务: {_options.LongTaskTimeoutSeconds}s");
                    await SendReplyAsync(eventType, payload, sb.ToString(), ct);
                }
                return true;

            case "/ping":
                await SendReplyAsync(eventType, payload,
                    "🏓 pong", ct);
                return true;

            default:
                await SendReplyAsync(eventType, payload,
                    $"未知命令: {command}\n\n发送 /help 查看可用命令列表。", ct);
                return true;
        }
    }

    /// <summary>
    /// Send a progress/comfort reply without replyToMsgId to avoid QQ Bot
    /// message dedup (40054005) with the final pi response.
    /// </summary>
    private async Task SendProgressReplyAsync(
        string eventType,
        QqMessagePayload payload,
        string text,
        CancellationToken ct)
    {
        var groupId = payload.GroupId;
        var userId = payload.Author?.Id;

        if (!string.IsNullOrEmpty(groupId))
        {
            await _apiClient.SendGroupMessageAsync(groupId, text, null, ct);
            _logger.LogDebug("Progress reply sent to group {GroupId}", groupId);
        }
        else if (!string.IsNullOrEmpty(userId))
        {
            await _apiClient.SendC2CMessageAsync(userId, text, null, ct);
            _logger.LogDebug("Progress reply sent to user {UserId}", userId);
        }
    }

    /// <summary>
    /// Send a reply message back to the user (C2C) or group.
    /// </summary>
    private async Task SendReplyAsync(
        string eventType,
        QqMessagePayload payload,
        string text,
        CancellationToken ct)
    {
        var groupId = payload.GroupId;
        var userId = payload.Author?.Id;
        var messageId = payload.Id;

        if (!string.IsNullOrEmpty(groupId))
        {
            await _apiClient.SendGroupMessageAsync(groupId, text, messageId, ct);
            _logger.LogDebug("Reply sent to group {GroupId} (msg: {MsgId})", groupId, messageId);
        }
        else if (!string.IsNullOrEmpty(userId))
        {
            await _apiClient.SendC2CMessageAsync(userId, text, messageId, ct);
            _logger.LogDebug("Reply sent to user {UserId} (msg: {MsgId})", userId, messageId);
        }
    }
}

