# Step 4: 消息路由与会话管理

## Goal

创建 Gateway/MessageRouter 模块，串联 QQ Bot 事件接收（Step 2）和 pi RPC 调用（Step 3），实现消息路由、排队、长任务处理和 Program.cs 整合。

## What I already know

* Step 2 提供 `QqBotClient`（Channel 事件源）和 `QqApiClient`（消息发送）
* Step 3 提供 `PiRpcSessionManager`（会话隔离的 pi 调用）
* Step 3 提供 `PiRpcClient`（SemaphoreSlim 串行执行，排队）
* `Program.cs` 中已有 echo reply placeholder，需要替换为真实 pi 调用
* DI 注册需要统一：Auth + QQ + Pi + Gateway 在一个 ServiceCollection 中
* 依赖流向：`Gateway/` → `QQ/` + `Pi/`

## Requirements

### MessageRouter
- [ ] 消费 QqBotClient 的 Channel 事件（C2C_MESSAGE_CREATE, GROUP_AT_MESSAGE_CREATE）
- [ ] 路由到 PiRpcSessionManager 获取回复
- [ ] 通过 QqApiClient 发送回复（群聊/私聊）
- [ ] 长任务模式：检测 pi 回复是否空/超时，先回复"处理中..."完成后补发
- [ ] 结构化日志（消息ID、群ID、用户ID、处理耗时）
- [ ] 优雅关闭（CancellationToken 传播）

### Program.cs 更新
- [ ] 统一 DI 注册：AddQrAuth + AddQqBot + AddPiRpc + MessageRouter
- [ ] 使用 Host.CreateDefaultBuilder 的标准 builder 模式（而不是手动 new ServiceCollection）
- [ ] 启动生命周期：get credentials → register all services → start token refresh → start bot → consume events
- [ ] 替换 echo reply 为 MessageRouter
- [ ] 优雅关闭顺序：stop bot → stop pi → stop token refresh

## Acceptance Criteria

- [ ] MessageRouter 收到 C2C 消息后路由到 pi 并回复
- [ ] MessageRouter 收到群 @ 消息后路由到 pi 并回复
- [ ] pi 超时时回复"处理中，请稍后..."
- [ ] 所有服务统一在 Host builder 中注册
- [ ] `dotnet build` 通过，0 errors 0 warnings
- [ ] 测试覆盖 MessageRouter（mock QQ + Pi）

## Out of Scope

* 消息持久化
* 速率限制（plan.md Step 5）
* pi 插件/自定义工具
* 富媒体消息
* Markdown 消息

## Technical Approach

### MessageRouter 核心流程

```
QqBotClient.Channel (QqEvent)
  → MessageRouter.ConsumeAsync
    → 解析 event.d 为 QqMessagePayload
    → PiRpcSessionManager.SendMessageAsync(message, groupId, userId)
    → 检查 response.TimedOut
      → timeout: 回复"处理中..."
      → success: 回复 response.Text
    → QqApiClient.SendC2C/GroupMessageAsync
```

### Program.cs 结构

```csharp
// 1. Get credential
var credential = await authService.LoadExistingCredentialAsync(...);
// 2. Register all services
builder.ConfigureServices(...AddQqBot(credential).AddPiRpc(config)...);
// 3. Build host
var host = builder.Build();
// 4. Start background services
await host.StartAsync(ct);
// 5. Wait for shutdown
await host.WaitForShutdownAsync(ct);
```
