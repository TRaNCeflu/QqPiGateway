# Journal - your-name (Part 1)

> AI development session journal
> Started: 2026-05-30

---



## Session 1: Phase 1 Implement + QQ Gateway Step 1

**Date**: 2026-05-30
**Task**: Phase 1 Implement + QQ Gateway Step 1

### Summary

Completed two tasks:\n1. Bootstrap Guidelines: filled all .trellis/spec/ backend + frontend spec files with project-specific conventions for .NET C# ASP.NET Core\n2. QQ Gateway Step 1: created QrAuthService with AES-256-GCM QR auth flow, QRCoder ASCII+PNG display, credential persistence; passed Code Review (5 issues fixed)

### Main Changes

(Add details)

### Git Commits

| Hash | Message |
|------|---------|
| `<no-git-repo>` | (see git log) |

### Testing

- [OK] (Add test results)

### Status

[OK] **Completed**

### Next Steps

- None - task complete

---

## Session 2: Step 2 — QQ Bot WebSocket 客户端

**Date**: 2026-05-30
**Task**: Step 2: QQ Bot WebSocket 客户端

### Summary

完成了 Step 2: QQ Bot WebSocket 客户端模块。实现了 WebSocket 长连接、OAuth Token 管理、消息发送 REST API、自动重连、心跳维持等核心功能，以及 17 个单元测试。

### Created Files

| File | Description |
|------|-------------|
| `QQ/QqAuthClient.cs` | OAuth 2.0 Token 管理：获取、缓存、过期前 15s 自动刷新、防并发、10 次失败终止 |
| `QQ/QqBotClient.cs` | WebSocket 客户端：连接、HELLO→IDENTIFY→READY、心跳、Channel 事件、自动重连、Resume、致命 close code 处理 |
| `QQ/QqApiClient.cs` | REST API 客户端：Gateway URL 获取、C2C/群聊消息发送、引用回复 |
| `QQ/QqExceptions.cs` | 异常类型：QqApiException、QqConnectionException（含 ShouldReconnect 标记） |
| `QQ/QqJsonContext.cs` | System.Text.Json source generator 上下文 |
| `QQ/QqServiceCollectionExtensions.cs` | DI 注册扩展方法 |
| `QQ/Models/QqAuthToken.cs` | Token 请求/响应 DTO |
| `QQ/Models/QqEvent.cs` | WebSocket 事件 envelope + DISPATCH payloads |
| `QQ/Models/QqMessage.cs` | 发送消息请求/响应 DTO |

### Modified Files

| File | Changes |
|------|---------|
| `Program.cs` | 集成 QQ Bot 服务：获取 credentials → 注册 QQ 服务 → 启动 WebSocket → 消费事件（echo） |
| `QqPiGateway.csproj` | 添加 InternalsVisibleTo 供测试使用 |

### Test Files

| File | Description |
|------|-------------|
| `QqDtoTests.cs` | 11 个 DTO 序列化/反序列化测试 |
| `QqAuthClientTests.cs` | 6 个 Token 管理测试（缓存、并发、错误处理、自动刷新） |

### Design Decisions

- 事件暴露：Channel&lt;QqEvent&gt;（System.Threading.Tasks.Channels），支持背压
- 重连：指数退避 1s→2s→4s→8s→16s，最多 5 次
- 心跳丢失：3 次 ACK 未收到 → 触发重连
- Token 刷新：过期前 15s（±500ms 随机化）
- WebSocket：ClientWebSocket（内置库，无第三方依赖）

### Build & Test

- Main project: `dotnet build` — 0 errors, 0 warnings
- Tests: 17/17 passed

### Status

[OK] **Completed (implementation phase)** — ready for trellis-check + complete


## Session 2: Step 2-4: QQ Bot WebSocket + pi RPC + 消息路由

**Date**: 2026-05-30
**Task**: Step 2-4: QQ Bot WebSocket + pi RPC + 消息路由
**Branch**: `main`

### Summary

完成了 QQ Bot WebSocket 客户端(Step2)、pi RPC 桥接模块(Step3)和消息路由与会话管理层(Step4)。包括 WebSocket 长连接(OAuth Token/心跳/自动重连/Resume)、REST API 消息发送、pi 子进程 JSONL 协议(流式聚合/超时控制/崩溃重启/多会话切换)、MessageRouter 编排层，以及 40 个单元测试。运行时集成测试验证通过：QR扫码流程可连通真实 QQ API，pi v0.78.0 可用。

### Main Changes

(Add details)

### Git Commits

| Hash | Message |
|------|---------|
| `a36f5be` | (see git log) |
| `6386821` | (see git log) |
| `1700313` | (see git log) |
| `002a876` | (see git log) |

### Testing

- [OK] (Add test results)

### Status

[OK] **Completed**

### Next Steps

- None - task complete


## Session 3: 扫码授权 404 修复

**Date**: 2026-05-30
**Task**: 扫码授权 404 修复
**Branch**: `main`

### Summary

Fixed QQ Bot QR scan 404 by replacing broken QR authorization with AppID/ClientSecret config flow (auth.json > appsettings.json > console prompt). Removed QRCoder dependency and all QR auth code.

### Main Changes

(Add details)

### Git Commits

| Hash | Message |
|------|---------|
| `b3bae1d` | (see git log) |

### Testing

- [OK] (Add test results)

### Status

[OK] **Completed**

### Next Steps

- None - task complete


## Session 4: 提交 pi RPC 修复

**Date**: 2026-05-30
**Task**: 提交 pi RPC 修复
**Branch**: `main`

### Summary

Fix pi RPC client: StreamReader concurrent read conflict, extension_ui_request deserialization, agent_start startup deadlock, update default provider/model to deepseek

### Main Changes

(Add details)

### Git Commits

| Hash | Message |
|------|---------|
| `26ffbe1` | (see git log) |

### Testing

- [OK] (Add test results)

### Status

[OK] **Completed**

### Next Steps

- None - task complete


## Session 5: 添加 Serilog 文件日志

**Date**: 2026-05-30
**Task**: 添加 Serilog 文件日志
**Branch**: `main`

### Summary

Add Serilog file logging with daily rolling (30-day retention), unified console output format, fix PiDtoTests for JsonElement? type change

### Main Changes

(Add details)

### Git Commits

| Hash | Message |
|------|---------|
| `f11b37fdf0868d947b00576928eb73325b199b0a` | (see git log) |

### Testing

- [OK] (Add test results)

### Status

[OK] **Completed**

### Next Steps

- None - task complete


## Session 6: 交互优化：命令、进度提示、部署

**Date**: 2026-05-30
**Task**: 交互优化：命令、进度提示、部署
**Branch**: `main`

### Summary

Pi RPC 修复（Error反序列化、超时崩溃）+ 内置命令（/help /model /new /status /ping）+ stall检测多级进度提示（5s/15s/25s）+ typing指示器 + pi工作目录隔离 + 超时延长(120s/300s) + 部署文档skill + 发布到~/customApplication/qqpi + 默认模型改为deepseek-v4-flash

### Main Changes

(Add details)

### Git Commits

| Hash | Message |
|------|---------|
| `74a3522` | (see git log) |
| `8b88cc9` | (see git log) |
| `f97b6ba` | (see git log) |
| `a917573` | (see git log) |
| `914b348` | (see git log) |
| `0b1e266` | (see git log) |
| `33c8c0c` | (see git log) |
| `06590b9` | (see git log) |
| `16497a2` | (see git log) |
| `dcd90de` | (see git log) |
| `f16367a` | (see git log) |

### Testing

- [OK] (Add test results)

### Status

[OK] **Completed**

### Next Steps

- None - task complete
