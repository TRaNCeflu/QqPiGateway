# Logging Guidelines

> How logging is done in this project.

---

## Overview

Logging uses **`Microsoft.Extensions.Logging`** (via `ILogger<T>`) with
the console provider by default. Structured logging via Serilog can be
added if file/JSON output is needed later.

---

## Log Levels

| Level | When to Use | Example |
|-------|-------------|---------|
| `Trace` | High-frequency diagnostic details | Every WebSocket frame received |
| `Debug` | Development-time debugging | Auth token refresh flow |
| `Information` | Normal operational events | Connection established, message sent |
| `Warning` | Recoverable issues, retries | WebSocket reconnect attempt, API rate limit |
| `Error` | Operation failures (non-fatal) | Message send failure, pi RPC crash |
| `Critical` | Cannot continue without admin action | QR auth failure, credential corruption |

---

## Structured Logging

Always use structured (named placeholder) logging, never string interpolation:

```csharp
// ✅ GOOD — queryable in log aggregators
_logger.LogInformation("Message {MsgId} routed to session {SessionId}", msgId, sessionId);

// ❌ BAD — meaningless string, no structured fields
_logger.LogInformation($"Message {msgId} routed");
```

### Required Fields

Every log entry should include context about the **operation**:

| Context | Example |
|---------|---------|
| QQ event ID | `eventId` |
| Group / user ID | `groupId`, `userId` |
| Session ID | `sessionId` |
| Correlation ID | `correlationId` (for multi-step operations) |

---

## What to Log

| Event | Level | Context |
|-------|-------|---------|
| Application start/stop | Info | Version, config hash (truncated) |
| WebSocket connected | Info | Gateway URL |
| WebSocket disconnected | Warning | Reason, uptime, reconnect attempt |
| Message received | Debug | Event type, author, group |
| Message sent | Info | Target, message ID, length |
| pi RPC started | Info | Session ID, pi path |
| pi RPC crashed | Error | Exit code, stderr, session ID |
| pi RPC response received | Debug | Session ID, response length |
| QR code displayed | Info | Task ID |
| QR auth success/failure | Info / Error | Task ID, retcode |
| Rate limit hit | Warning | Endpoint, retry-after |
| Configuration loaded | Info | Config section names (NOT values) |

---

## What NOT to Log

- **QQ access tokens** — redact or mask in logs
- **Client secrets** — never log plaintext secrets
- **User message content at Info+ levels** — Debug/Trace only, with clear warning
- **Full pi RPC stderr** — log first/last N chars, not the entire output
- **Exception stack traces for expected errors** — log message only

```csharp
// ✅ GOOD — masked credential
_logger.LogInformation("Authorization successful, AppId {AppId}", appId);

// ❌ BAD — plaintext secret
_logger.LogInformation("Client secret is {Secret}", secret);
```

---

## Console Output Format

Default format (ILogger console provider):

```
[2026-05-30 10:30:15.123 +08:00] [INF] [QqBotClient] WebSocket connected to wss://api.sgroup.qq.com/v1/gateway
[2026-05-30 10:30:16.456 +08:00] [WRN] [QqBotClient] WebSocket disconnected, reconnecting in 5s
```

Timestamps in local time with offset. Log level in 3-letter abbreviation.
Category name matches the class name.

---

## Common Mistakes

- Using `Console.WriteLine` instead of `ILogger<T>` — bypasses structured logging.
- Logging PII or secrets — see "What NOT to Log" above.
- Over-logging at Info level (every heartbeat ping/pong, every timer tick).
- Not including enough context to trace a request across modules.
