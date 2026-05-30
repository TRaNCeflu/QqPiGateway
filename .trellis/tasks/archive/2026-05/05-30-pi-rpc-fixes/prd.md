# 提交 pi RPC 修复

## Goal
提交并归档 pi RPC 客户端的 3 个修复，这些修复已经在调试中验证通过。

## Changes

1. **`Pi/Models/PiRpcEvent.cs`**: `Message` 字段类型从 `PiRpcMessage?` 改为 `JsonElement?`，兼容 pi CLI 输出的 `extension_ui_request` 事件（`message` 字段为字符串而非对象）

2. **`Pi/PiRpcClient.cs`**: 
   - 修复 `StreamReader` 并发读取冲突：移除 `WaitForAgentStartAsync`，改为 ReadLoopAsync 内通过 `TaskCompletionSource` 等待，或跳过等待（pi 只在处理 prompt 后输出 `agent_start`，启动时不会）
   - 移除启动时对 `agent_start` 的死锁等待

3. **`appsettings.json`**: provider/model 更新为 `deepseek/deepseek-v4-pro`（原 `claude/claude-sonnet-4-20250514` 已不可用）

## Verification

- [x] `dotnet build` — 0 errors, 0 warnings
- [x] `dotnet test` — 40/40 passed
- [x] 全链路测试通过：QQ 消息 → pi RPC (deepseek) → 回复发送成功
