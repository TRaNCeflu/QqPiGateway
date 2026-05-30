# Error Handling

> How errors are handled in this project.

---

## Overview

This project is a **network-heavy gateway** — most errors come from:
- QQ Bot API failures (WebSocket disconnect, REST 4xx/5xx)
- pi RPC sub-process crashes or timeouts
- QR authorization failures (network, decryption)

The error handling strategy is **recover-and-retry** with structured logging,
not crash-on-failure.

---

## Error Types

```csharp
/// <summary>
/// Base exception for QQ API communication failures.
/// </summary>
public class QqApiException : Exception
{
    public int HttpStatusCode { get; }
    public string? ErrorCode { get; }

    public QqApiException(string message, int httpStatusCode, string? errorCode = null)
        : base(message)
    {
        HttpStatusCode = httpStatusCode;
        ErrorCode = errorCode;
    }
}

/// <summary>
/// WebSocket connection failure (transient — should trigger reconnect).
/// </summary>
public class QqConnectionException : QqApiException
{
    public bool ShouldReconnect { get; } = true;
    // ...
}

/// <summary>
/// pi RPC sub-process failure (crash, timeout, or protocol error).
/// </summary>
public class PiRpcException : Exception
{
    public int? ExitCode { get; }
    public TimeSpan? Duration { get; }
    // ...
}

/// <summary>
/// QR authorization flow failure.
/// </summary>
public class QrAuthException : Exception
{
    public string? TaskId { get; }
    public int? RetCode { get; }
    // ...
}
```

**Do NOT** create exception types for individual scenarios unless they carry
structured data that the caller needs to inspect for recovery logic.

---

## Error Handling Patterns

### WebSocket Reconnect (recoverable)

```csharp
private async Task RunWithReconnectAsync(CancellationToken ct)
{
    while (!ct.IsCancellationRequested)
    {
        try
        {
            await ConnectAndListenAsync(ct);
        }
        catch (QqConnectionException ex) when (ex.ShouldReconnect)
        {
            _logger.LogWarning(ex, "WebSocket disconnected, reconnecting in {Delay}s", _retryDelay);
            await Task.Delay(_retryDelay, ct);
            _retryDelay = Backoff(_retryDelay);  // exponential backoff, capped
        }
        catch (OperationCanceledException)
        {
            break;  // graceful shutdown
        }
    }
}
```

### pi RPC Timeout (isolated failure)

```csharp
try
{
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    var response = await _rpcClient.SendAsync(request, cts.Token);
    // ...
}
catch (TimeoutException)
{
    _logger.LogWarning("pi RPC timed out after 30s for session {SessionId}", sessionId);
    await KillAndRestartRpcProcessAsync(sessionId);
    throw new PiRpcException("pi RPC timed out") { ... };
}
```

### Non-recoverable (fail fast, log, exit)

```csharp
// QR auth network failure — cannot continue without credentials
try
{
    await _qrAuthService.AuthorizeAsync(ct);
}
catch (QrAuthException ex) when (ex.RetCode is not null and not 0)
{
    _logger.LogCritical(ex, "QR authorization failed with retcode {RetCode}", ex.RetCode);
    throw;  // let Host.Run() handle termination
}
```

---

## API Error Responses

**This project has no HTTP API endpoint** — it is a console-hosted gateway.
Errors are surfaced via:
1. **Structured logs** (see [logging-guidelines.md](./logging-guidelines.md))
2. **Console output** during QR authorization (user-facing)
3. **QQ message replies** — error messages sent back to the user ("处理失败，请稍后重试")

---

## Logging Errors

Always use structured logging, never string interpolation:

```csharp
// ✅ GOOD
_logger.LogError(ex, "Failed to send message to group {GroupId}, event {EventId}", groupId, eventId);

// ❌ BAD
_logger.LogError($"Failed to send message to group {groupId}");
```

---

## Common Mistakes

1. **Swallowing exceptions without logging** — always log at appropriate level before catching.
2. **Catching `Exception` in generic code** — catch specific exception types.
3. **Using `Thread.Sleep` instead of `await Task.Delay`** — blocks the thread pool.
4. **Not propagating cancellation tokens** — all async network methods should accept and forward `CancellationToken`.
5. **Mixing recoverable and fatal errors** — use discriminated exception types vs a single `Exception` catch-all.
