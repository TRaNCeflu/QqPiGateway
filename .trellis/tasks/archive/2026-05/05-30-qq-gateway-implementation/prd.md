# QQ Gateway Implementation

## Goal

构建一个 .NET 网关，桥接 **QQ 开放平台（官方 Bot API v2）** 和 **pi coding agent**，让 QQ 用户可以通过 QQ 消息与 pi AI 对话。

## What I already know

* plan.md 定义了完整架构：QQ Bot WebSocket → .NET Gateway → pi RPC
* 技术栈：ASP.NET Core (控制台托管)、WebSocket Client、System.Text.Json、ILogger
* 授权方式：扫码授权（create_bind_task + poll_bind_result + AES-GCM 解密）
* 事件接收：WebSocket 出站长连接（无需公网 IP）
* pi 集成：pi --mode rpc (JSONL stdin/stdout)
* 会话隔离：每群/每用户独立 pi session
* 项目结构已明确定义：Auth/、QQ/、Pi/、Gateway/ 四个模块
* 后端 spec 文件已填充（`.trellis/spec/backend/`）

## Assumptions (temporary)

* QQ Bot API v2 的版本兼容性：默认最新稳定版
* pi --mode rpc 的流式响应格式符合标准 JSONL
* 单机部署，不考虑横向扩展

## Open Questions

<!-- 等待逐步讨论 -->


## Requirements (evolving)

### 消息场景
- [x] 群聊 @ 机器人 → 触发 pi 回复
- [x] 私聊消息 → 触发 pi 回复
- [ ] 不考虑：频道消息、私信指令

### 功能模块
- [ ] 扫码授权：AES-256 密钥 → 创建绑定任务 → 终端显示二维码 → 轮询结果 → 解密凭据 → 持久化
- [ ] QQ Bot WebSocket 客户端：OAuth 2.0 → 获取网关地址 → 建立 wss 连接 → 心跳 → 消息解析 → 发送回复
- [ ] pi RPC 桥接：子进程管理 → JSONL 协议封装 → 流收集 → 分档超时处理
- [ ] 消息调度：队列防并发 → 会话隔离 → @触发 → 长任务"处理中"回复

### 已决定的配置

#### pi RPC 配置
- pi 路径：`appsettings.json` 中可配置（默认 `pi`）
- 超时分两档：
  - 普通消息：30 秒超时
  - 长任务：120 秒超时（由消息内容特征触发，如包含特定关键词或用户标记）
- 会话隔离：`--session-dir <path>` 每个群/用户独立目录
- AI 模型：`appsettings.json` 中可配置 `provider` 和 `model`（如 `claude` / `claude-sonnet-4-20250514`）

#### WebSocket 重连
- 策略：指数退避，初始 1s → 2s → 4s → 8s → 16s（上限 30s）
- 不设最大重试次数 — 程序运行期间持续重连
- 退出条件：仅程序关闭（CancellationToken）或认证 token 过期不可恢复

#### 消息队列
- 方案：`System.Threading.Channels.Channel<T>`，每个群/用户一个独立队列
- 队列按 session（群 ID / 用户 ID）隔离，串行消费
- 优点：群/用户之间互不阻塞，单群内消息有序处理

#### 二维码显示
- 终端输出：QRCoder 生成 ASCII art（██ 块），纯文本兼容所有终端
- 图片文件：同时保存二维码 PNG 到 `qr-{task_id}.png`，方便手机扫码
- 扫码后自动删除图片文件

#### 部署平台
- 目标：全平台（macOS / Linux / Windows）
- 路径处理：使用 `Path.Combine()`，避免硬编码分隔符
- 进程管理：`System.Diagnostics.Process` 各平台兼容
- 二维码终端显示：Windows 可能需要额外处理控制台编码

#### 启动流程
- 自动检测：`auth.json` 存在 → 跳过扫码直接连接 QQ
- `auth.json` 不存在 → 触发扫码流程 → 扫码完成自动继续启动
- 凭据过期检测：API 调用返回 401 → 清除 auth.json → 重新扫码

## Acceptance Criteria (evolving)

* [ ] 扫码后 60 秒内获得凭据并持久化
* [ ] WebSocket 断线后自动重连（指数退避，最多 5 次）
* [ ] 用户发 QQ 消息给机器人 → pi 回复 → 收到回复
* [ ] 多群/多用户同时使用，会话互不干扰

## Definition of Done

* Tests added/updated (unit/integration where appropriate)
* Lint / typecheck / CI green
* Docs/notes updated if behavior changes

## Out of Scope (explicit)

* 多 QQ bot 同时运行（多 AppId）
* 接入其他 IM 平台（飞书、钉钉、Discord）
* Web 管理面板
* 敏感词过滤 / 消息审计
* 富文本回复（代码块、图片、链接）— MVP 阶段纯文本

## MVP Scope（已确认包含）

### 核心流程（plan.md Step 1~5）
- [ ] Step 1: 扫码授权（QR 码 → AppID + Secret）
- [ ] Step 2: QQ Bot WebSocket 客户端（wss + 心跳 + 重连）
- [ ] Step 3: pi RPC 桥接（子进程 + JSONL + 分档超时）
- [ ] Step 4: 消息调度 + 会话管理（Channel 队列 + session 隔离 + @触发）
- [ ] Step 5: 整合串联（控制台托管 + 一键启动 + 优雅退出）

### 扩展功能（包含在 MVP）
- [ ] pi 子进程崩溃自动重启
- [ ] QQ API Rate Limit 处理（检测 429 响应，退避重试）
- [ ] 基础指令：`/help`、`/clear`、`/status`
- [ ] 长任务：发送「处理中」占位消息，完成后替换


## Technical Notes

* 当前项目无数据库依赖（参见 `.trellis/spec/backend/database-guidelines.md`）
* 异常处理模式参考 `.trellis/spec/backend/error-handling.md`
* 凭据存储：单 bot，本地 `auth.json`（gitignore），明文存储（扫码 AES-GCM 解密后直接持久化）

## Research References

* [`research/pi-rpc-protocol.md`](research/pi-rpc-protocol.md) — pi RPC 模式完整协议（JSONL stdin/stdout、事件流、会话管理）
* [`research/qq-bot-api-protocol.md`](research/qq-bot-api-protocol.md) — QQ Bot API v2 协议（WebSocket 帧、OPCode、Intents、心跳、REST 发送）

## pi RPC 集成要点（研究结论）

| 要点 | 结论 |
|------|------|
| 框架 | JSONL over stdin/stdout，`\n` 分割 |
| 发送消息 | `{"type":"prompt","message":"..."}` |
| 流式响应 | `message_update` → `text_delta` 累积 |
| 会话隔离 | `--session-dir <path>` 每群/每用户 |
| 超时终止 | 发送 `{"type":"abort"}` |
| .NET 实现 | `System.Diagnostics.Process` + 自定义行读取器
