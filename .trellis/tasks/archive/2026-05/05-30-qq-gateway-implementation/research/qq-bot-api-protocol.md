# QQ Bot API v2 协议研究

来源：QQ Bot 官方文档 (bot.q.qq.com)、官方 Go SDK (tencent-connect/botgo)、官方 Node SDK

## 关键发现

### 1. WebSocket → Webhook 迁移中

botgo 仓库 README 明确指出：
> "websocket 事件推送链路将在 2024 年年底前逐步下线，后续官方不再维护。新的 webhook 事件回调链路目前在灰度验证"

灰度期间旧 bot 仍可用 WebSocket，但新开发应考虑 Webhook 方案。本项目暂用 WebSocket（链路的灰度过渡期还在持续）。

### 2. WebSocket 协议帧格式

```json
{
  "op": 0,        // OPCode
  "s": 12345,     // 序列号（用于 resume）
  "t": "EVENT",   // 事件类型（仅 OP 0 时有值）
  "d": {...},     // 数据 payload
  "id": "xxx"     // 事件 ID
}
```

### 3. OPCode 定义

| OP | 名称 | 方向 | 说明 |
|----|------|------|------|
| 0 | Dispatch | 收到 | 服务器推送事件，包含事件类型和数据 |
| 1 | Heartbeat | 发送 | 客户端心跳 |
| 2 | Identity | 发送 | 客户端鉴权（连接后首次发送） |
| 6 | Resume | 发送 | 断线重连恢复 session |
| 7 | Reconnect | 收到 | 服务器要求重新连接 |
| 9 | InvalidSession | 收到 | session 无效，需要重新鉴权 |
| 10 | Hello | 收到 | 连接建立后的第一个消息，包含 heartbeat_interval |
| 11 | HeartbeatAck | 收到 | 心跳确认 |

### 4. 连接流程

```
Client                          Server
  │                               │
  │── 连接 wss://gateway ──────→  │
  │                               │
  │←── Hello (OP 10) ────────────│  {d: {heartbeat_interval: 30000}}
  │                               │
  │── Identity (OP 2) ──────────→│  {d: {token: "QQBot xxx", intents: N, shard: [0,1]}}
  │                               │
  │←── Ready (OP 0, Dispatch) ───│  {t: "READY", d: {version: 1, session_id: "xxx", ...}}
  │                               │
  │── Heartbeat (OP 1) ─────────→│  每 heartbeat_interval/2 ~ interval 毫秒
  │←── HeartbeatAck (OP 11) ─────│
  │                               │
  │←── Event (OP 0, Dispatch) ───│  {t: "GROUP_AT_MESSAGE_CREATE", d: {...}}
  │                               │
```

### 5. Intents（事件订阅位掩码）

| Intent | 值 | 包含事件 |
|--------|-----|---------|
| IntentGroupMessages | 1 << 25 (33554432) | GROUP_AT_MESSAGE_CREATE, C2C_MESSAGE_CREATE, SUBSCRIBE_MESSAGE_STATUS, FRIEND_ADD, FRIEND_DEL |
| IntentGuildAtMessage | 1 << 30 (1073741824) | AT_MESSAGE_CREATE（频道@） |
| IntentGuildMessages | 1 << 9 (512) | MESSAGE_CREATE（频道消息） |

本项目的 intents = IntentGroupMessages (33554432)

### 6. 相关事件类型

| 事件 | 说明 |
|------|------|
| `GROUP_AT_MESSAGE_CREATE` | 群聊中 @ 机器人 |
| `C2C_MESSAGE_CREATE` | 用户私聊机器人 |
| `FRIEND_ADD` | 好友添加 |
| `FRIEND_DEL` | 好友删除 |

### 7. 消息数据结构

```json
{
  "op": 0,
  "s": 123,
  "t": "GROUP_AT_MESSAGE_CREATE",
  "d": {
    "group_id": "xxx",
    "group_openid": "xxx",
    "content": "消息内容 @机器人",
    "author": {
      "member_openid": "xxx"
    },
    "id": "msg_id",
    "timestamp": "2026-01-01T00:00:00+08:00"
  }
}
```

### 8. 认证 Token

Identity 中的 token 格式为 `QQBot {access_token}`（即 "QQBot " + OAuth 2.0 access token）。

### 9. 鉴权数据 (Identity)

```json
{
  "op": 2,
  "d": {
    "token": "QQBot xxx",
    "intents": 33554432,
    "shard": [0, 1],
    "properties": {
      "$os": "linux",
      "$browser": "QqPiGateway",
      "$device": "QqPiGateway"
    }
  }
}
```

### 10. 重连机制

- 断线后尝试 **Resume** (OP 6)，带上 `token`, `session_id`, `seq`
- 如果收到 InvalidSession (OP 9)，需要重新做完整的 Identity 鉴权
- Resume 不成功 → 重新连接 WebSocket → Hello → Identity → 重新开始

### 11. 发送消息（REST API）

```
POST https://api.sgroup.qq.com/v2/groups/{group_openid}/messages
Authorization: QQBot {access_token}
Body: {
  "content": "回复内容",
  "msg_type": 0,
  "msg_id": "xxx"  // 回复引用的消息 ID
}
```

私聊：
```
POST https://api.sgroup.qq.com/v2/users/{user_openid}/messages
```

### 12. OpenAPI 端点

| 端点 | 用途 |
|------|------|
| POST /app/getAppAccessToken | OAuth 2.0 获取 access_token |
| GET /gateway | 获取 WebSocket 网关地址 |
| POST /v2/groups/{group_openid}/messages | 发送群消息 |
| POST /v2/users/{user_openid}/messages | 发送私聊消息 |
| POST /gateway/bot | 获取带 shard 的网关地址 |

### 13. WebSocket 心跳策略

- Hello 中的 `heartbeat_interval` 是建议值（毫秒）
- 客户端应在此间隔内发送 Heartbeat (OP 1)，通常每 interval 毫秒发送一次
- 服务器回复 HeartbeatAck (OP 11)
- 如果连续收不到 HeartbeatAck，准备断线重连

### 14. 速率限制 (Rate Limit)

QQ Bot API 的 REST 接口有频率限制：
- 具体限制数值从 API 响应头获取：`X-RateLimit-Remaining`, `X-RateLimit-Reset`, `X-RateLimit-Bucket`
- 收到 429 → 读取 `Retry-After` 头，退避等待
- WebSocket 本身不受速率限制，但发送消息的 REST API 受限制
