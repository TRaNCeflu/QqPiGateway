# Step 3: pi RPC 桥接

## Goal

构建 pi coding agent 的 RPC 桥接模块，实现 .NET Gateway 与 pi 子进程之间的 JSONL 协议通信。pi 进程以 `--mode rpc` 模式运行，通过 stdin/stdout 接收 prompt 并流式返回回复。

## What I already know

* 项目根目录 `/Users/trance/codeProjects/QqPiGateway`，.NET 10.0
* Step 1（QR 扫码授权）和 Step 2（QQ Bot WebSocket 客户端）已完成
* `Program.cs` 中有 echo 回复的 placeholder，需替换为 pi 调用
* `appsettings.json` 已有 `PiRpc` 配置节：
  - `Path`: "pi"（CLI 路径）
  - `TimeoutSeconds`: 30（普通超时）
  - `LongTaskTimeoutSeconds`: 120（长任务超时）
  - `SessionDir`: ""（默认为空，使用 pi 默认路径）
  - `Provider`: "claude"
  - `Model`: "claude-sonnet-4-20250514"

## Research References

* [`research/pi-rpc-protocol.md`](research/pi-rpc-protocol.md) 已从 Step 1 存档中获取

### Key Research Findings (pi RPC 协议)

1. **进程模型**：`pi --mode rpc` 启动子进程，stdin/stdout 使用 JSONL 帧
2. **命令格式**：每行一个 JSON 对象，如 `{"type":"prompt","message":"..."}`
3. **事件流**：stdout 输出 `agent_start` → `turn_start` → `message_update` (text_delta) → `message_end` → `turn_end` → `agent_end`
4. **流式响应**：通过 `text_delta` 事件收集增量文本，聚合为完整回复
5. **会话隔离**：`--session-dir <path>` 按组/用户隔离会话；`switch_session` 命令切换会话
6. **超时处理**：可通过 `get_state` 检查状态，`abort` 中止
7. **行式读取**：`\n` 分隔的 JSONL，需要自定义行读取器

## Requirements

### PiRpcClient (pi 子进程管理)
- [ ] 启动 `pi --mode rpc` 子进程，重定向 stdin/stdout
- [ ] JSONL 命令帧写入（`prompt`、`steer`、`abort`、`new_session`、`switch_session`）
- [ ] JSONL 事件帧读取 + 行缓冲解析
- [ ] 流式响应收集：`text_delta` → 完整消息聚合
- [ ] 超时控制：单个 prompt 超时 -> `abort` 中止
- [ ] 进程崩溃自动重启（指数退避，最多 3 次）
- [ ] 优雅关闭：发送空 stdin EOF，等待子进程退出
- [ ] 使用 CancellationToken 传播

### PiRpcSessionManager (多会话管理)
- [ ] 按 QQ 群/用户隔离会话（`--session-dir`）
- [ ] 每条消息自动 `switch_session` 到对应会话
- [ ] 空闲会话超时清理

### PiRpcOptions (配置 POCO)
- [ ] 映射 `appsettings.json:PiRpc` 配置节
- [ ] 支持 Path、TimeoutSeconds、LongTaskTimeoutSeconds、SessionDir、Provider、Model

### 事件模型
- [ ] `PiRpcEvent` — 统一的 RPC 事件 union（agent_start, text_delta, agent_end 等）
- [ ] `PiRpcResponse` — 完整 RPC 回复（含流式聚合后的文本）

### 基础设施
- [ ] `PiRpcException` — RPC 子进程失败异常（含 ExitCode, Duration）
- [ ] 结构化日志（遵循 logging-guidelines.md）
- [ ] 所有异步方法传播 CancellationToken
- [ ] DI 注册扩展方法

## Acceptance Criteria

- [ ] 启动 pi --mode rpc 进程并收到 agent_start 事件
- [ ] 发送 prompt 后收集到完整文本回复（含 text_delta 聚合）
- [ ] 多个连续 prompt 按序列处理
- [ ] 超时后 abor 当前 prompt 不影响后续
- [ ] 进程崩溃后自动重启（最多 3 次）
- [ ] 按群/用户切换 session 不丢失上下文
- [ ] `dotnet build` 通过，无警告
- [ ] 关键路径有单元测试（JSONL 解析、命令构建、超时处理）

## Definition of Done

* 代码编译通过（`dotnet build`），无警告/错误
* 与 spec 规范文件保持一致
* 目录结构符合 `directory-structure.md` 规划
* 核心路径有单元测试
* 关键日志点覆盖（进程启动、连接、断开、崩溃、消息收/发、超时）

## Technical Approach

### 模块文件结构

```
Pi/
├── PiRpcClient.cs                # RPC 子进程管理 + JSONL 协议
├── PiRpcSessionManager.cs        # 多会话管理
├── PiRpcOptions.cs               # 配置 POCO
├── PiRpcException.cs             # 异常类型
├── Models/
│   ├── PiRpcCommand.cs           # 命令帧 DTO
│   └── PiRpcEvent.cs             # 事件帧 DTO
└── PiServiceCollectionExtensions.cs  # DI 注册
```

### 核心流程

```
用户消息 → PiRpcSessionManager → switch_session → PiRpcClient.send prompt
  → subprocess stdin → pi agent → subprocess stdout
  → JSONL 行读取 → text_delta 聚合 → 完整回复 → 返回
```

### 进程生命周期

```
Startup: pi --mode rpc --session-dir {dir} --provider claude --model xxx
  → 等待 agent_start 事件确认进程就绪
  → 进入 idle 状态

On Message:
  → Ensure pi process is running (lazy start)
  → switch_session(session_for_group/user)
  → send prompt
  → 收集 text_delta 事件直到 agent_end 或 turn_end
  → 聚合为完整回复文本

On Crash:
  → 检测进程退出（stdout 关闭 / WaitForExit）
  → 指数退避重启（1s, 2s, 4s，最多 3 次）

On Shutdown:
  → 发送空 stdin EOF，等待进程退出（5s 超时）
  → Kill 强制终止
```

### JSONL 行读取

```csharp
// 使用 StreamReader.ReadLineAsync 按行读取 stdout
while (!ct.IsCancellationRequested)
{
    var line = await reader.ReadLineAsync(ct);
    if (line is null) break; // stdout closed → process exited
    var evt = JsonSerializer.Deserialize<PiRpcEvent>(line);
    // dispatch event
}
```

## Decision (ADR-lite)

**Context**: pi RPC 协议已通过研究确认，具体配置已在 appsettings.json 中定义
**Decision**:
- 使用 `Process` + `StreamReader`/`StreamWriter` 管理子进程
- 使用 System.Text.Json source generators（与项目规范一致）
- 会话管理：通过 `switch_session` 命令切换，而非启动多个 pi 进程
- 进程全局单例：一个 pi 进程处理所有群/用户的请求（通过 session 隔离）
- 进程启动：Lazy（按需启动），收到首条消息时启动
- 响应收集：`ConcurrentDictionary<string, StringBuilder>` 按消息ID聚合 text_delta
**Consequences**:
- 单进程模式降低资源占用
- `switch_session` 天然支持会话隔离
- 流式聚合需要消息ID路由

## Out of Scope

* 多 pi 进程负载均衡
* 消息队列（Step 4）
* 富媒体消息处理
* pi 插件/自定义工具调用

## Open Questions

以下问题有待用户确认：

1. ✅ **pi 进程启动时机**：按需启动（Lazy）— 收到第一条 QQ 消息时启动 pi 进程
2. ✅ **超时策略**：分阶段 — 短消息（<200 字符）使用 30s 超时；长/复杂消息使用 120s 超时
3. ✅ **同时处理多条消息**：排队 — 使用 SemaphoreSlim(1,1) 串行执行；完整队列能力由 Step 4 消息路由实现

## Technical Notes

### pi RPC 命令格式

```json
// 发送 prompt
{"type":"prompt","message":"用户提问"}

// 新会话
{"type":"new_session"}

// 切换会话
{"type":"switch_session","sessionPath":"path/to/session.json"}

// 中止
{"type":"abort"}

// 获取状态
{"type":"get_state"}
```

### pi RPC 事件格式

```json
{"type":"agent_start"}
{"type":"turn_start"}
{"type":"message_start","message":{"id":"msg_xxx","role":"assistant"}}
{"type":"message_update","message":{"id":"msg_xxx"},"assistantMessageEvent":{"type":"text_delta","delta":"回复内容..."}}
{"type":"message_end"}
{"type":"turn_end"}
{"type":"agent_end","generatedMessages":[...]}
```

### 现有相关文件

```
QqPiGateway/
├── appsettings.json         # 已有 PiRpc 配置节
├── Pi/                      # 待创建
└── Program.cs               # 需集成 PiRpc 服务
```
