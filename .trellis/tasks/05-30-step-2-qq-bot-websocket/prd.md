# Step 2: QQ Bot WebSocket 客户端

## Goal

构建 QQ Bot WebSocket 客户端模块，实现与 QQ 开放平台的 WebSocket 长连接，用于接收消息事件（私聊 C2C / 群聊 @），并通过 REST API 发送回复消息。这是整个网关的核心事件接收层。

## What I already know

* 项目根目录 `/Users/trance/codeProjects/QqPiGateway`，.NET 10.0，ASP.NET Core 控制台托管
* Step 1 (QR 扫码授权) 已完成 — `QqCredential` 已持久化到 `~/.qqpi/auth.json`，包含 `AppId` 和 `ClientSecret`
* `Program.cs` 中已有 auth flow，credentials 已就绪
* 目标架构：QQ 开放平台 (wss://) → .NET Gateway → pi RPC
* 事件通过 WebSocket 出站连接接收（无需公网 IP）
* HTTP 回复通过 REST API 发送 (`api.sgroup.qq.com`)

## Research References

* [`research/websocket-protocol.md`](research/websocket-protocol.md) — QQ Bot API v2 WebSocket 协议完整参考（Opcode、心跳、Resume、Close Codes、REST API）

### Key Research Findings

1. **OAuth Endpoint**: `POST https://bots.qq.com/app/getAppAccessToken` → `{"access_token", "expires_in": "7200"}`
2. **Gateway**: `GET https://api.sgroup.qq.com/gateway/bot` → `{"url": "wss://...", "shards": 1, "session_start_limit": {...}}`
3. **Intent**: `IntentGroupMessages = 1 << 25 = 33554432` 同时覆盖 C2C 和群@消息
4. **WebSocket 帧协议**：Opcode 0-13，HELLO(op10) → IDENTIFY(op2) → HEARTBEAT(op1/11) → DISPATCH(op0)
5. **Resume 机制**：session_id 来自 READY 事件，断线后发送 RESUME(op6)；close code 4006/4007/4009 → 清 session 重新 IDENTIFY
6. **致命错误**：close code 4914(offline) / 4915(banned) → 不可重连
7. **心跳间隔**：由 HELLO 帧中的 `heartbeat_interval` (ms) 指定
8. **REST 回复消息**：`POST /v2/users/{user_id}/messages` 和 `/v2/groups/{group_id}/messages`，`Authorization: QQBot {token}`
9. **Token 刷新**：SDK 在过期前 9 秒（±500ms 随机化）自动刷新；连续 10 次失败 panic

## Requirements

### QqAuthClient (OAuth 2.0 Token 管理)
- [ ] 使用 AppId + ClientSecret 获取 AccessToken（`POST /apps/getAppAccessToken`）
- [ ] 缓存 token 在内存中
- [ ] token 过期前自动刷新（9s 前 ±500ms 随机化）
- [ ] 防并发刷新（同一时间只允许一次刷新）
- [ ] 连续 10 次刷新失败→抛出终止异常

### QqBotClient (WebSocket 客户端)
- [ ] 获取 Gateway URL（`GET /gateway/bot`）
- [ ] 建立 WSS 长连接
- [ ] HELLO → IDENTIFY（含正确 intent 位掩码）→ 等待 READY
- [ ] 定时心跳（HEARTBEAT op1 / HEARTBEAT_ACK op11）
- [ ] 接收 DISPATCH 事件（解析 `C2C_MESSAGE_CREATE` 和 `GROUP_AT_MESSAGE_CREATE`）
- [ ] 断开自动重连（指数退避，最终放弃前至少 3 次重试）
- [ ] Resume 机制：有 session_id → RESUME；无 session_id → 完整 IDENTIFY
- [ ] 致命 close code (4914/4915) → 不重连，抛终止异常
- [ ] 心跳 3 次未收到 ACK → 判定断线，触发重连
- [ ] 接收 Op 7 RECONNECT → 主动重连（保持 session_id）

### QqApiClient (REST API 消息发送)
- [ ] 发送 C2C 文本消息（`POST /v2/users/{user_id}/messages`）
- [ ] 发送群聊文本消息（`POST /v2/groups/{group_id}/messages`）
- [ ] 支持引用回复（传 msg_id）
- [ ] 使用 `IHttpClientFactory` 管理 HttpClient

### 事件模型
- [ ] `QqEvent` — 统一的 WebSocket 事件 envelope（op, d, s, t, id）
- [ ] `QqMessagePayload` — C2C / Group @ 消息内容结构
- [ ] 事件类型枚举 `QqEventType`（C2C_MESSAGE_CREATE, GROUP_AT_MESSAGE_CREATE, READY, RESUME 等）

### 基础设施
- [ ] 异常类型：`QqApiException` (HTTP 错误)、`QqConnectionException`（WebSocket 断开，支持重连标记）
- [ ] 结构化日志（遵循 logging-guidelines.md）
- [ ] 所有异步方法传播 CancellationToken
- [ ] DI 注册扩展方法 `QqServiceCollectionExtensions`

## Acceptance Criteria

- [ ] 凭据有效时可建立 WebSocket 连接并收到 READY 事件
- [ ] 心跳按 HELLO 指定间隔发送，收到 HEARTBEAT_ACK
- [ ] 收到 C2C 消息时解析为 `QqMessagePayload` 对象
- [ ] 收到群 @ 消息时解析为 `QqMessagePayload` 对象
- [ ] 可发送文本回复到私聊和群聊
- [ ] WebSocket 断开后自动重连，最多 5 次，指数退避（1s, 2s, 4s, 8s, 16s）
- [ ] 有 session_id 时断线重连使用 RESUME（不丢失事件）
- [ ] close code 4006/4007/4009 → 清除 session，使用全新 IDENTIFY
- [ ] close code 4914/4915 → 不重连，抛异常
- [ ] AccessToken 过期前自动刷新
- [ ] Ctrl+C 时优雅关闭 WebSocket 和 token 刷新循环
- [ ] `dotnet build` 通过，无警告
- [ ] 关键路径有单元测试（DTO 解析、token 管理、重连逻辑）

## Definition of Done

* 代码编译通过，无警告/错误（`TreatWarningsAsErrors`）
* 与 spec 规范文件保持一致（error-handling，logging，quality-guidelines）
* 目录结构符合 `directory-structure.md` 规划
* 核心路径有单元测试（xUnit）
* 关键日志点覆盖（连接、断开、重连、心跳、消息收发）
* API 模型使用 System.Text.Json source generators

## Technical Approach

### 模块文件结构（符合 directory-structure.md）

```
QQ/
├── QqAuthClient.cs              # OAuth 2.0 Token 管理
├── QqBotClient.cs                # WebSocket 客户端 + 心跳 + 重连
├── QqApiClient.cs                # REST API 消息发送
├── QqServiceCollectionExtensions.cs  # DI 注册
├── Models/
│   ├── QqEvent.cs                # WebSocket 事件 envelope + DISPATCH payloads
│   ├── QqMessage.cs              # 发送消息请求/响应 DTO
│   └── QqAuthToken.cs            # Token 请求/响应 DTO
```

### 核心状态机

```
Disconnected → Connecting → Connected (HELLO received)
  → Identifying (IDENTIFY sent) → Ready (READY, session established)
  → Heartbeating (regular heartbeat)
  → [disconnect] → Reconnecting → [has session_id? → RESUME : IDENTIFY]
  → [fatal close code 4914/4915] → Failed (abort)
```

### 错误处理策略

- **短暂断开** → 指数退冲重连（1s, 2s, 4s, 8s, 16s, 最多 5 次）
- **session 失效** (4006/4007/4009) → 清 session，重新 IDENTIFY
- **Token 认证失败** (4004) → 刷新 token，重新 IDENTIFY
- **致命错误** (4914/4915) → 抛出 `QqConnectionException(ShouldReconnect=false)`
- **心跳丢失** → 3 次未收到 ACK，主动关闭，触发重连

### Token 刷新策略

- 后台循环，过期前 15s 发起刷新（±500ms 随机化）
- 使用 SemaphoreSlim(1,1) 防并发
- 连续 10 次失败 → 抛出 `QqApiException`

## Decision (ADR-lite)

**Context**: QQ Bot API v2 WebSocket 协议细节已通过研究确认
**Decision**: 
- 使用 `System.Net.WebSockets.ClientWebSocket`（内置库，无需第三方）
- 使用 System.Text.Json source generators（与项目规范一致）
- 协议帧解析采用 opcode 分发模式
- 重连策略：指数退避（1s 基数，2 倍增长，16s 上限）
- Resume 优先：优先尝试 RESUME，失败后降级为 IDENTIFY
**Consequences**:
- 无第三方 WS 依赖，减少版本冲突
- Source generators 提供 AOT-ready 序列化
- 清晰的 opcode 分发使协议扩展容易

## Out of Scope

* 消息队列、会话管理 → Step 4
* pi RPC 桥接 → Step 3
* Markdown / 富媒体消息
* 多机器人/多账号管理
* 消息过滤/审核
* 分片 (sharding) 连接（单分片即可）
* Webhook 回调模式

## Decision (ADR-lite)

**已确认设计决策**:
- WebSocket 实现：`System.Net.WebSockets.ClientWebSocket`（内置库）
- 序列化：System.Text.Json source generators
- 帧解析：opcode 分发模式
- 重连：指数退避，Resume 优先
- **事件暴露**：QqBotClient 使用 `Channel<QqEvent>`（System.Threading.Tasks.Channels），下游异步读取
  - Channel 天然解耦、支持背压、适合消息峰值
  - 后续 MessageRouter 通过 `channel.Reader.ReadAllAsync()` 消费

## Open Questions

以下问题有待用户确认：

1. ✅ **心跳丢失检测阈值**：3 次心跳 ACK 丢失 → 判定断线，触发重连
2. ✅ **重连参数**：指数退避 1s→2s→4s→8s→16s，最多 5 次
3. ✅ **Token 刷新提前量**：过期前 15s 发起刷新

## Technical Notes

### 关键 NuGet 包（需添加）
```xml
<PackageReference Include="System.Text.Json" />  <!-- 框架自带，无需显式添加 -->
```
WebSocket 使用 `System.Net.WebSockets.ClientWebSocket`（.NET 内置，无需额外包）

### 已验证的 API 端点

| 功能 | 端点 | 方法 |
|------|------|------|
| OAuth Token | `POST https://bots.qq.com/app/getAppAccessToken` | POST |
| Gateway URL | `GET https://api.sgroup.qq.com/gateway/bot` | GET |
| 发送 C2C | `POST https://api.sgroup.qq.com/v2/users/{user_id}/messages` | POST |
| 发送群聊 | `POST https://api.sgroup.qq.com/v2/groups/{group_id}/messages` | POST |

### 事件类型枚举
```csharp
enum QqOpCode { Dispatch = 0, Heartbeat = 1, Identify = 2, Resume = 6, Reconnect = 7,
                InvalidSession = 9, Hello = 10, HeartbeatAck = 11 }
```

### 现有目录结构
```
QqPiGateway/
├── Program.cs
├── Auth/         (已完成)
└── QQ/           (待创建)
```
