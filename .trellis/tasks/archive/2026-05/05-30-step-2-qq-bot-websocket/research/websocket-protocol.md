# QQ Bot API v2 WebSocket Protocol Reference

> Source: Reverse-engineered from Tencent's official Go SDK (`tencent-connect/botgo`) and REST API resource definitions. Official docs at `bot.q.qq.com` now require authentication/403 for most pages.

## Table of Contents

1. [Protocol Overview](#1-protocol-overview)
2. [Connection Lifecycle](#2-connection-lifecycle)
3. [Opcode Reference](#3-opcode-reference)
4. [JSON Frame Formats](#4-json-frame-formats)
5. [Event Types (DISPATCH)](#5-event-types-dispatch)
6. [Intents (Bitmask)](#6-intents-bitmask)
7. [Heartbeat Mechanism](#7-heartbeat-mechanism)
8. [Reconnect & Resume](#8-reconnect--resume)
9. [WebSocket Close Codes](#9-websocket-close-codes)
10. [REST API: Gateway & OAuth](#10-rest-api-gateway--oauth)
11. [REST API: Sending Messages](#11-rest-api-sending-messages)
12. [Key Implementation Notes for .NET](#12-key-implementation-notes-for-net)

---

## 1. Protocol Overview

- **Transport**: WSS (WebSocket Secure)
- **Data format**: JSON text frames
- **Frame structure**: Discord-like opcode-based protocol
- **Authentication**: OAuth 2.0 Bearer token (`QQBot {access_token}`)
- **Gateway endpoint**: `GET https://api.sgroup.qq.com/gateway/bot`
- **OAuth endpoint**: `POST https://bots.qq.com/app/getAppAccessToken`
- **Intents-based event subscription**: Bitmask selects which events to receive
- **Sharding supported**: Multiple parallel connections for high-load bots

---

## 2. Connection Lifecycle

```
Client                          Server
  |                               |
  |-- 1. GET /gateway/bot ------->|
  |<-- {"url": "wss://..."} ------|
  |                               |
  |-- 2. WSS Connect ------------>|
  |<-- OP 10 HELLO ---------------|  { "op": 10, "d": { "heartbeat_interval": 30000 } }
  |                               |
  |-- 3. OP 2 IDENTIFY ---------->|  { "op": 2, "d": { "token": "QQBot xxx", "intents": ..., "shard": [0,1] } }
  |<-- OP 0 DISPATCH (READY) -----|  { "op": 0, "t": "READY", "d": { "session_id": "...", "version": 1, "user": {...}, "shard": [0,1] } }
  |                               |
  |   === HEARTBEAT LOOP ===      |
  |-- OP 1 HEARTBEAT (seq) ------>|
  |<-- OP 11 HEARTBEAT_ACK -------|
  |                               |
  |   === EVENTS ===              |
  |<-- OP 0 DISPATCH (event) -----|  { "op": 0, "t": "C2C_MESSAGE_CREATE", "s": 1, "d": {...} }
```

### Key Steps:

1. **Get Gateway URL**: REST call to `/gateway/bot` with `Authorization: QQBot {token}`
2. **Open WebSocket**: Connect to the returned WSS URL
3. **Receive HELLO**: Server sends opcode 10 with `heartbeat_interval` (ms)
4. **Send IDENTIFY**: Authenticate with token + intents + shard config
5. **Receive READY**: Server assigns `session_id` for resume purposes
6. **Heartbeat**: Send opcode 1 at the negotiated interval; server replies opcode 11
7. **Receive events**: Opcode 0 DISPATCH with typed event data

---

## 3. Opcode Reference

| Opcode | Constant Name      | Direction     | Description                           |
|--------|--------------------|---------------|---------------------------------------|
| 0      | `WSDispatchEvent`  | Server→Client | Event dispatch (messages, etc.)       |
| 1      | `WSHeartbeat`      | Client→Server | Heartbeat ping (includes last seq)    |
| 2      | `WSIdentity`       | Client→Server | Authentication/session initiation     |
| 6      | `WSResume`         | Client→Server | Resume a disconnected session         |
| 7      | `WSReconnect`      | Server→Client | Server requests reconnect             |
| 9      | `WSInvalidSession` | Server→Client | Session is invalid (re-identify)      |
| 10     | `WSHello`          | Server→Client | Initial greeting (incl. heartbeat)    |
| 11     | `WSHeartbeatAck`   | Server→Client | Heartbeat acknowledgment              |
| 12     | `HTTPCallbackAck`  | Both          | HTTP callback acknowledgment          |
| 13     | `HTTPCallbackValidation` | Both    | HTTP callback validation              |

*Note: Opcodes 3, 4, 5, 8 are unused (Discord compatibility gap).*

### Source (`websocket_opcode.go`):

```go
const (
    WSDispatchEvent OPCode = iota  // 0
    WSHeartbeat                     // 1
    WSIdentity                      // 2
    _                               // 3 (Presence Update)
    _                               // 4 (Voice State Update)
    _                               // 5
    WSResume                        // 6
    WSReconnect                     // 7
    _                               // 8 (Request Guild Members)
    WSInvalidSession                // 9
    WSHello                         // 10
    WSHeartbeatAck                  // 11
    HTTPCallbackAck                 // 12
    HTTPCallbackValidation          // 13
)
```

---

## 4. JSON Frame Formats

### Common Frame Structure

Every WebSocket message follows this structure:

```json
{
  "op": <int>,          // opcode
  "d": <any>,           // data payload
  "s": <uint32>,        // sequence number (only on DISPATCH events)
  "t": "<string>",      // event type (only on DISPATCH events)
  "id": "<string>"      // event ID (optional)
}
```

### 4.1 HELLO (Op 10, Server→Client)

Received immediately after WebSocket connection. Contains the heartbeat interval.

```json
{
  "op": 10,
  "d": {
    "heartbeat_interval": 30000
  }
}
```

- `heartbeat_interval`: Interval in **milliseconds** at which the client should send heartbeats.

### 4.2 IDENTIFY (Op 2, Client→Server)

Sent after HELLO to authenticate and declare intents/sharding.

```json
{
  "op": 2,
  "d": {
    "token": "QQBot <access_token>",
    "intents": 33554432,
    "shard": [0, 1],
    "properties": {
      "$os": "linux",
      "$browser": "qqpi",
      "$device": "qqpi"
    }
  }
}
```

| Field        | Type            | Description                                         |
|--------------|-----------------|-----------------------------------------------------|
| `token`      | string          | `"QQBot " + access_token` (note: **with** prefix)   |
| `intents`    | uint (bitmask)  | Bitwise-OR of desired intents (see §6)              |
| `shard`      | [uint, uint]    | `[shard_id, total_shards]`; both 0-based            |
| `properties` | object          | Optional client metadata (`$os`, `$browser`, `$device`) |

### 4.3 READY (Op 0 DISPATCH, Server→Client)

The first DISPATCH event after successful IDENTIFY. Contains session info for resume.

```json
{
  "op": 0,
  "s": 1,
  "t": "READY",
  "d": {
    "version": 1,
    "session_id": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
    "user": {
      "id": "user_openid",
      "username": "BotName",
      "bot": true
    },
    "shard": [0, 1]
  }
}
```

- `session_id`: **Critical** — must be saved for resume on reconnect.
- `shard`: Confirms the assigned shard.

### 4.4 HEARTBEAT (Op 1, Client→Server)

Periodically sent at the interval specified in HELLO.

```json
{
  "op": 1,
  "d": <last_sequence_number_or_null>
}
```

- `d`: The `s` (sequence) value from the last received DISPATCH event. **Can be `null`** (or 0) if no events have been received yet. The Go SDK uses `c.session.LastSeq` (uint32, default 0).

### 4.5 HEARTBEAT_ACK (Op 11, Server→Client)

Sent by server in response to each HEARTBEAT.

```json
{
  "op": 11,
  "d": null
}
```

- No specific data. Just confirms the heartbeat was received.

### 4.6 DISPATCH (Op 0, Server→Client)

Event payloads. The structure depends on the `t` (type) field.

```json
{
  "op": 0,
  "s": 42,
  "t": "C2C_MESSAGE_CREATE",
  "id": "event_id_string",
  "d": {
    "id": "message_id",
    "content": "Hello bot!",
    "author": {
      "id": "user_openid",
      "username": "UserName"
    },
    "group_id": "",
    "channel_id": "",
    "timestamp": "2024-01-01T00:00:00+08:00",
    "edited_timestamp": "",
    "mention_everyone": false,
    "attachments": [],
    "embeds": []
  }
}
```

- `s`: Sequence number — **monotonically increasing**. Save this for resume.
- `t`: Event type string (see §5).
- `id`: Event ID (can be used as `event_id` when sending reply).
- `d`: Event-specific data.

### 4.7 RESUME (Op 6, Client→Server)

Sent to resume a previous session after disconnect.

```json
{
  "op": 6,
  "d": {
    "token": "<raw_access_token>",
    "session_id": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
    "seq": 42
  }
}
```

| Field        | Description                                                    |
|-------------|----------------------------------------------------------------|
| `token`     | **Just the access token** (no "QQBot " prefix — different from IDENTIFY!) |
| `session_id`| The `session_id` received from the READY event                  |
| `seq`       | The last `s` (sequence) received before disconnect              |

**Important difference**: IDENTIFY sends `"QQBot {access_token}"` while RESUME sends just the raw `access_token`.

### 4.8 RECONNECT (Op 7, Server→Client)

Server requests the client to reconnect (e.g., for shard rebalancing).

```json
{
  "op": 7
}
```

- No data payload. Client should disconnect and perform a **resume** (not a fresh identify).

### 4.9 INVALID_SESSION (Op 9, Server→Client)

Session is invalid. Client may need to re-identify.

```json
{
  "op": 9,
  "d": false
}
```

- `d`: `true` = can resume (retry identify), `false` = session dead (must re-identify fresh).
  - But in practice, the Go SDK treats this as a permanent failure requiring fresh identify.

### 4.10 HTTP_CALLBACK_ACK / HTTP_CALLBACK_VALIDATION (Ops 12/13)

Used in the webhook callback mode (not WebSocket). Out of scope for this module.

---

## 5. Event Types (DISPATCH)

For **Step 2**, the two primary event types are:

| Event Type              | Description                          | Required Intent            |
|-------------------------|--------------------------------------|---------------------------|
| `C2C_MESSAGE_CREATE`    | Private chat (C2C) message sent to bot | `IntentGroupMessages`    |
| `GROUP_AT_MESSAGE_CREATE`| Group message @-mentioning the bot   | `IntentGroupMessages`    |

Other event types available (for future steps):

| Event Type                      | Intent                      |
|---------------------------------|-----------------------------|
| `GUILD_CREATE` / `UPDATE` / `DELETE` | `IntentGuilds`         |
| `CHANNEL_CREATE` / `UPDATE` / `DELETE` | `IntentGuilds`      |
| `GUILD_MEMBER_ADD` / `UPDATE` / `REMOVE` | `IntentGuildMembers` |
| `MESSAGE_CREATE` / `DELETE`     | `IntentGuildMessages`       |
| `AT_MESSAGE_CREATE`             | `IntentGuildAtMessage`      |
| `DIRECT_MESSAGE_CREATE` / `DELETE` | `IntentDirectMessages`   |
| `FRIEND_ADD` / `FRIEND_DEL`     | `IntentGroupMessages`       |
| `SUBSCRIBE_MESSAGE_STATUS`      | `IntentGroupMessages`       |
| `ENTER_AIO`                     | `IntentEnterAIO`            |
| `INTERACTION_CREATE`            | `IntentInteraction`         |

---

## 6. Intents (Bitmask)

Intents are declared during IDENTIFY via a bitmask. Multiple intents are combined with bitwise OR.

| Intent Constant            | Bit Position | Value     | Events Covered                        |
|---------------------------|-------------|-----------|---------------------------------------|
| `IntentGuilds`            | 0           | 1         | Guild/channel create/update/delete      |
| `IntentGuildMembers`      | 1           | 2         | Guild member add/update/remove          |
| `IntentGuildBans`         | 2           | 4         | Guild ban events                        |
| `IntentGuildEmojis`       | 3           | 8         | Emoji events                            |
| `IntentGuildIntegrations` | 4           | 16        | Integration events                      |
| `IntentGuildWebhooks`     | 5           | 32        | Webhook events                          |
| `IntentGuildInvites`      | 6           | 64        | Invite events                           |
| `IntentGuildVoiceStates`  | 7           | 128       | Voice state events                      |
| `IntentGuildPresences`    | 8           | 256       | Presence events                         |
| `IntentGuildMessages`     | 9           | 512       | Channel message create/delete           |
| `IntentGuildMessageReactions` | 10      | 1024      | Message reaction add/remove             |
| `IntentGuildMessageTyping` | 11         | 2048      | Typing indicator                        |
| `IntentDirectMessages`    | 12          | 4096      | Direct message events                   |
| `IntentEnterAIO`          | 23          | 8388608   | Enter AIO event                         |
| **`IntentGroupMessages`** | **25**      | **33554432** | **Group @-mention + C2C messages**   |
| `IntentInteraction`       | 26          | 67108864  | Interaction events                      |
| `IntentAudit`             | 27          | 134217728 | Audit events                            |
| `IntentForum`             | 28          | 268435456 | Forum/thread events                     |
| `IntentAudio`             | 29          | 536870912 | Audio bot events                        |
| `IntentGuildAtMessage`    | 30          | 1073741824| @-only guild messages                   |

**For Step 2**: Only `IntentGroupMessages` (value **33554432** = `1 << 25`) is needed. This covers both `C2C_MESSAGE_CREATE` and `GROUP_AT_MESSAGE_CREATE`.

---

## 7. Heartbeat Mechanism

### Flow

1. Server sends HELLO with `heartbeat_interval` (in milliseconds)
2. Client starts a timer at that interval
3. Each tick: Client sends `{ "op": 1, "d": <last_seq> }`
4. Server responds with `{ "op": 11, "d": null }`
5. If HEARTBEAT_ACK is not received or the connection drops → trigger reconnect

### Implementation Details (from Go SDK)

- Client sets a default 60-second ticker initially
- On receiving HELLO, resets the ticker to `heartbeat_interval` milliseconds
- Heartbeat data (`d`) contains the `LastSeq` (last `s` from DISPATCH events)
- On start, `LastSeq = 0`, so initial heartbeat is `{ "op": 1, "d": 0 }`
- After each DISPATCH, update `LastSeq` if the sequence > 0

### Heartbeat in .NET

```csharp
// Pseudo-code
var heartbeatInterval = helloData.HeartbeatInterval; // ms
using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(heartbeatInterval));

while (await timer.WaitForNextTickAsync(cancellationToken))
{
    var frame = new WsFrame { OpCode = 1, Data = _lastSeq };
    await SendJsonAsync(frame, cancellationToken);
}
```

---

## 8. Reconnect & Resume

### Resume Flow

```
Disconnect detected
    │
    ├─ Has session_id? ──Yes──► OP 6 RESUME ──► Server accepts? ──Yes──► Events continue
    │                               │                                        │
    │                               │                               Server rejects (4006/4007/4009)
    │                               │                                        │
    │                               ▼                                        ▼
    └─ No session_id? ──► OP 2 IDENTIFY ──► Fresh connection (new session_id)
```

### Go SDK Logic (from `sessions/local/local.go`)

```go
// If session id is not empty → RESUME
// If session id is empty → IDENTIFY
if session.ID != "" {
    err = wsClient.Resume()
} else {
    err = wsClient.Identify()
}
```

### Error Classification

| Condition                        | Action                                  |
|----------------------------------|-----------------------------------------|
| Close code 4006 (session invalid) | Clear session_id + seq, re-IDENTIFY    |
| Close code 4007 (invalid seq)    | Clear session_id + seq, re-IDENTIFY    |
| Close code 4009 (session timeout)| Cannot resume, clear session, re-IDENTIFY |
| Close code 4004 (auth fail)      | Refresh token, then attempt reconnect   |
| Close code 4914 (bot offline)    | **Fatal** — do not reconnect            |
| Close code 4915 (bot banned)     | **Fatal** — do not reconnect            |
| Op 7 RECONNECT received          | Disconnect and RESUME (keep session_id) |
| Op 9 INVALID_SESSION received    | Treat as unrecoverable, re-IDENTIFY     |

### Retry Strategy (from Go SDK local manager)

- Sessions are placed into a buffered channel
- After any non-fatal error, the session (possibly with cleared ID/seq) is put **back into the channel** for retry
- The channel drives automatic reconnection without recursion
- Connection interval is governed by `SessionStartLimit.MaxConcurrency`:
  - `CalcInterval(MaxConcurrency)` = `2.0 / MaxConcurrency` seconds between connection attempts
  - Typically 1 second per connection
- **Fatal errors** (bot offline/banned) cause a panic → process exit

---

## 9. WebSocket Close Codes

These are server-initiated close codes that can be received during disconnect:

| Code | Constant                          | Meaning                     | Reconnect Strategy          |
|------|-----------------------------------|------------------------------|-----------------------------|
| 4000 | `WSCodeBackendUnknownError`       | Unknown error                | Retry with resume           |
| 4001 | `WSCodeBackendUnknownOpCode`      | Invalid opcode               | Retry with resume           |
| 4002 | `WSCodeBackendDecodeError`        | Malformed frame              | Retry with resume           |
| 4003 | `WSCodeBackendNotAuthenticate`    | Not authenticated            | Re-IDENTIFY                 |
| 4004 | `WSCodeBackendAuthenticationFail` | Authentication failed        | Refresh token, reconnect    |
| 4005 | `WSCodeBackendAlreadyAuthenticate`| Already authenticated        | Ignore / reconnect          |
| 4006 | `WSCodeBackendSessionNoLongerValid` | Session invalid           | Re-IDENTIFY (clear session) |
| 4007 | `WSCodeBackendInvalidSeq`         | Invalid sequence             | Re-IDENTIFY (clear session) |
| 4008 | `WSCodeBackendRateLimit`          | Rate limited                 | Retry with backoff          |
| 4009 | `WSCodeBackendSessionTimeOut`     | Session expired              | Re-IDENTIFY (cannot resume) |
| 4010 | `WSCodeBackendInvalidShard`       | Invalid shard                | Re-IDENTIFY with corrected shard |
| 4011 | `WSCodeBackendShardingRequired`   | Sharding rebalance           | Reconnect with resume       |
| 4012 | `WSCodeBackendInvalidAPIVersion`  | Invalid API version          | Check SDK version           |
| 4013 | `WSCodeBackendInvalidIntents`     | Invalid intents              | Fix intents, reconnect      |
| 4014 | `WSCodeBackendDisallowdIntents`   | Unauthorized intents         | Fix intents, reconnect      |
| 4914 | `WSCodeBackendBotOffline`         | Bot has been taken offline   | **Fatal**                   |
| 4915 | `WSCodeBackendBotBanned`          | Bot has been banned          | **Fatal**                   |

---

## 10. REST API: Gateway & OAuth

### 10.1 OAuth Token

```http
POST https://bots.qq.com/app/getAppAccessToken
Content-Type: application/json

{
    "appId": "your_app_id",
    "clientSecret": "your_client_secret"
}
```

Response:

```json
{
    "code": 0,
    "message": "",
    "access_token": "eyJhbGciOi...",
    "expires_in": "7200"
}
```

Key notes:
- `expires_in` is a **string** in the response (the Go SDK has custom unmarshaling for this)
- Token lifetime: 7200 seconds (2 hours)
- The Go SDK refreshes **9 seconds before expiry** (with ±500ms randomization to avoid thundering herd)
- Token is cached in memory and refreshed in a background goroutine
- On refresh failure, retries after 1 second; after 10 consecutive failures, panics
- `singleflight` package is used to prevent concurrent token refreshes

### 10.2 Gateway URL

```http
GET https://api.sgroup.qq.com/gateway/bot
Authorization: QQBot <access_token>
```

Response:

```json
{
    "url": "wss://api.sgroup.qq.com/websocket/",
    "shards": 1,
    "session_start_limit": {
        "total": 1000,
        "remaining": 999,
        "reset_after": 86400000,
        "max_concurrency": 1
    }
}
```

| Field                              | Description                                      |
|------------------------------------|--------------------------------------------------|
| `url`                              | WebSocket endpoint URL                           |
| `shards`                           | Recommended shard count                          |
| `session_start_limit.total`        | Total session starts permitted                   |
| `session_start_limit.remaining`    | Remaining session starts                         |
| `session_start_limit.reset_after`  | Milliseconds until limit resets                  |
| `session_start_limit.max_concurrency` | Max concurrent connection attempts per 2 seconds |

**Important**: The API endpoint is `/gateway/bot`, not `/gateway`. The `/gateway` endpoint exists but returns `url` without shards/limits info. Use `/gateway/bot`.

### 10.3 REST Auth Header Format

All REST API calls use:

```
Authorization: QQBot <access_token>
X-Union-Appid: <app_id>
```

---

## 11. REST API: Sending Messages

### 11.1 Send C2C Message

```http
POST https://api.sgroup.qq.com/v2/users/{user_id}/messages
Authorization: QQBot <access_token>
Content-Type: application/json

{
    "content": "回复消息内容",
    "msg_type": 0,
    "msg_id": "original_msg_id",
    "event_id": "original_event_id"
}
```

| Field      | Type   | Required | Description                                              |
|------------|--------|----------|----------------------------------------------------------|
| `content`  | string | Yes      | Message text content                                     |
| `msg_type` | int    | No       | 0=text, 2=markdown, 3=ark, 4=embed, 7=rich media        |
| `msg_id`   | string | No       | To reply to a specific message (passive message context)  |
| `event_id` | string | No       | Alternative to `msg_id` for event correlation            |
| `msg_seq`  | uint   | No       | Deduplication sequence for msg_id/event_id               |

### 11.2 Send Group Message

```http
POST https://api.sgroup.qq.com/v2/groups/{group_id}/messages
Authorization: QQBot <access_token>
Content-Type: application/json

{
    "content": "回复消息内容",
    "msg_type": 0,
    "msg_id": "original_msg_id"
}
```

### 11.3 Withdraw Message

```http
DELETE https://api.sgroup.qq.com/v2/groups/{group_id}/messages/{message_id}
DELETE https://api.sgroup.qq.com/v2/users/{user_id}/messages/{message_id}
```

### 11.4 Upload Rich Media (for images, files, video)

```http
POST https://api.sgroup.qq.com/v2/groups/{group_id}/files
POST https://api.sgroup.qq.com/v2/users/{user_id}/files
```

For reference only — Step 2 scope is text-only messages.

### 11.5 Message Type Constants

| Constant       | Value | Description             |
|----------------|-------|-------------------------|
| `TextMsg`      | 0     | Plain text              |
| `MarkdownMsg`  | 2     | Markdown formatted      |
| `ArkMsg`       | 3     | Ark template message    |
| `EmbedMsg`     | 4     | Embed card message      |
| `ATMsg`        | 5     | @-message               |
| `InputNotify`  | 6     | Input status notification |
| `RichMediaMsg` | 7     | Rich media (image/video/file) |

---

## 12. Key Implementation Notes for .NET

### 12.1 Dependencies

- `System.Net.WebSockets.ClientWebSocket` (built-in .NET) — no external WS library needed
- `System.Text.Json` for JSON serialization
- `Microsoft.Extensions.Logging` for structured logging

### 12.2 Core State Machine

```
Disconnected → Connecting → Connected (HELLO received)
    → Identifying (IDENTIFY sent) → Ready (READY received, session established)
    → Heartbeating (regular heartbeat loop)
    → [on disconnect] → Reconnecting (RESUME if session_id exists, else IDENTIFY)
```

### 12.3 Critical Data to Persist Per Session

```csharp
class QqBotSession
{
    string? SessionId;      // From READY event; null before first identify
    uint LastSeq;           // Last s from DISPATCH; 0 initially
    string? GatewayUrl;     // From /gateway/bot response
    int ShardId;
    int ShardCount;
    string? BotUserId;      // Bot's own user ID from READY
}
```

### 12.4 Reconnect Logic (Pseudo-Code)

```csharp
async Task ReconnectAsync(QqBotSession session, CancellationToken ct)
{
    int attempt = 0;
    const int maxAttempts = 5;
    while (!ct.IsCancellationRequested && attempt < maxAttempts)
    {
        try
        {
            attempt++;
            var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri(session.GatewayUrl), ct);

            // Wait for HELLO
            var hello = await ReceiveFrameAsync(ws, ct);
            // Start heartbeat timer with hello.HeartbeatInterval

            if (!string.IsNullOrEmpty(session.SessionId))
            {
                // Attempt RESUME
                await SendResumeFrameAsync(ws, session, ct);
            }
            else
            {
                // Fresh IDENTIFY
                await SendIdentifyFrameAsync(ws, intent, ct);
            }

            // Enter main listen loop
            await ListenLoopAsync(ws, session, ct);
            return; // Normal exit
        }
        catch (Exception ex) when (IsFatalError(ex))
        {
            throw; // Bot banned/offline — abort
        }
        catch
        {
            // Exponential backoff: 1s, 2s, 4s, 8s, 16s
            await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt - 1)), ct);
        }
    }
}
```

### 12.5 Heartbeat Implementation

```csharp
// Start after receiving HELLO
var interval = TimeSpan.FromMilliseconds(helloData.HeartbeatInterval);
using var timer = new PeriodicTimer(interval);

while (await timer.WaitForNextTickAsync(ct))
{
    var heartbeat = new WsFrame { Op = 1, Data = session.LastSeq };
    await ws.SendAsync(Serialize(heartbeat), WebSocketMessageType.Text, true, ct);
}
```

### 12.6 Token Refresh

```csharp
// Start after auth, refresh before expiry
async Task RefreshTokenLoopAsync(CancellationToken ct)
{
    while (!ct.IsCancellationRequested)
    {
        var expiry = currentToken.Expiry;
        var refreshAt = expiry - TimeSpan.FromSeconds(15); // 15s buffer
        var delay = refreshAt - DateTime.UtcNow;
        if (delay > TimeSpan.Zero)
            await Task.Delay(delay, ct);
        else
            await Task.Delay(TimeSpan.FromSeconds(1), ct);

        currentToken = await FetchNewTokenAsync(ct);
    }
}
```

### 12.7 Error Handling Matrix

| Scenario                              | Action                                          |
|---------------------------------------|-------------------------------------------------|
| WSS connect fails                     | Retry with exponential backoff                  |
| HELLO not received within 10s         | Close and retry                                 |
| IDENTIFY fails (4004)                 | Refresh token, retry IDENTIFY                   |
| Close code 4006/4007/4009             | Clear session, fresh IDENTIFY                   |
| Close code 4914/4915                  | Abort (bot offline/banned)                      |
| Op 7 RECONNECT                        | Close, RESUME with same session_id              |
| Access token refresh fails            | Keep trying with 1s delay, max 10 retries       |
| Heartbeat not ACK'd for 3 intervals   | Assume connection dead, trigger reconnect       |

### 12.8 Testing Strategy (Without Real Credentials)

- **DTO parsing tests**: Unit test JSON deserialization of every frame type against fixture files
- **Token management tests**: Mock `HttpClient` to test token fetch, caching, refresh timing
- **Reconnect logic tests**: Mock `ClientWebSocket` to test state transitions, backoff, resume vs identify decisions
- **Integration test**: If real credentials available, test full lifecycle against sandbox API

---

## References

1. Tencent QQ Bot Go SDK: https://github.com/tencent-connect/botgo
2. Tencent QQ Bot Python SDK: https://github.com/tencent-connect/botpy
3. Tencent QQ Bot Node SDK: https://github.com/tencent-connect/bot-node-sdk
4. Official Docs: https://bot.q.qq.com/wiki/develop/api-v2/ (requires auth for detailed pages)

> **Note**: The official QQ Bot team has announced that the WebSocket event push channel will be gradually deprecated by the end of 2024, in favor of a Webhook-based callback channel. However, existing bots can continue using WebSocket during the grace period. This implementation targets the WebSocket path.
