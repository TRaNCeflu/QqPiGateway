# QqPiGateway — 项目计划

## 目标

构建一个 .NET 网关，桥接 **QQ 开放平台（官方 Bot API）** 和 **pi coding agent**，让 QQ 用户可以通过 QQ 消息与 pi 对话。

## 架构

```
QQ 开放平台 (api.sgroup.qq.com)
       │  WebSocket 出站连接 (wss://)
       │  REST API (出站 HTTP)
       │
       ▼
┌─────────────────────────────────────────────┐
│         .NET Gateway (ASP.NET Core)          │
│                                              │
│  ┌──────────┐  ┌──────────┐  ┌──────────┐  │
│  │ QQ Bot   │  │ pi RPC   │  │ 会话管理  │  │
│  │ WebSocket│  │ 客户端   │  │ (每群    │  │
│  │ 客户端   │◄►│          │  │  独立)   │  │
│  └──────────┘  └────┬─────┘  └──────────┘  │
└─────────────────────┼───────────────────────┘
                      │
                      ▼
              pi --mode rpc (子进程)
```

## 核心技术决策

| 决策 | 方案 |
|------|------|
| QQ 协议 | **官方 QQ Bot API v2**（非逆向协议） |
| 事件接收 | **WebSocket 长连接**（出站，无需公网 IP） |
| 授权方式 | **扫码授权**（类似 Hermes，无需手动注册） |
| pi 集成 | **RPC 模式** (pi --mode rpc, JSONL stdin/stdout) |
| 会话隔离 | 每个 QQ 群/用户独立 pi session |
| 框架 | ASP.NET Core + 控制台托管 |

## 实施步骤

### Step 1: 扫码授权模块（QR 码 → AppID + Secret）

- [ ] 实现生成 AES-256 密钥
- [ ] 调用 QQ `create_bind_task` API 创建绑定任务
- [ ] 生成二维码 URL 并在终端显示
- [ ] 轮询 `poll_bind_result` API 等待扫码完成
- [ ] AES-256-GCM 解密获得 client_secret
- [ ] 持久化存储凭据（可复用）

### Step 2: QQ Bot WebSocket 客户端

- [ ] OAuth 2.0 认证（AppID + Secret → AccessToken）
- [ ] 获取 WebSocket 网关地址（GET /gateway）
- [ ] 建立 WebSocket 长连接（wss://）
- [ ] 心跳维护（自动重连机制）
- [ ] 解析消息事件（C2C 私聊 / Group 群聊 @）
- [ ] REST API 发送回复消息
- [ ] Markdown 消息支持

### Step 3: pi RPC 桥接

- [ ] PiRpcClient：管理 pi --mode rpc 子进程
- [ ] stdin/stdout JSONL 协议封装
- [ ] 流式响应收集（text_delta → 完整回复）
- [ ] 超时与错误处理

### Step 4: 消息调度与会话管理

- [ ] 消息队列（防并发冲突）
- [ ] 每群/每用户独立 pi session（--session-dir）
- [ ] 群聊 @ 机器人 → 触发 pi
- [ ] 私聊消息 → 触发 pi
- [ ] 长任务：先回复"处理中"，完成后补发

### Step 5: 整合串联

- [ ] 控制台托管，合一运行
- [ ] 一键扫码授权 + 启动
- [ ] 日志与健康检查
- [ ] 优雅退出

## QQ Bot API 参考

### 认证
```
POST https://bots.qq.com/app/getAppAccessToken
Body: {"appId": "xxx", "clientSecret": "xxx"}
→ {"access_token": "...", "expires_in": 7200}
```

### 扫码授权
```
POST https://q.qq.com/lite/create_bind_task
Body: {"key": "base64-aes-key"}
→ {"retcode": 0, "data": {"task_id": "xxx"}}

POST https://q.qq.com/lite/poll_bind_result
Body: {"task_id": "xxx"}
→ {"retcode": 0, "data": {"status": 2, "bot_appid": "...", "bot_encrypt_secret": "...", "user_openid": "..."}}
```

### WebSocket
```
GET https://api.sgroup.qq.com/gateway
→ {"url": "wss://..."}
```

### 事件格式（WebSocket 帧）
```json
{
  "type": "C2C_MESSAGE_CREATE",
  "id": "...",
  "content": {
    "id": "msg_id",
    "content": "用户消息内容",
    "author": {"id": "user_openid", "username": "昵称"},
    "group_id": "",  // 群聊时不为空
    "channel_id": ""
  }
}
```

### 发送消息（REST API）
```
POST https://api.sgroup.qq.com/v2/groups/{group_id}/messages
Authorization: QQBot {access_token}
Body: {"content": "回复内容", "msg_type": 0, "msg_id": "xxx"}
```

## NuGet 包依赖

- `Microsoft.Extensions.Hosting` — 控制台托管
- `System.Net.WebSockets.Client` — WebSocket 客户端
- `System.Security.Cryptography` — AES-256-GCM 加解密
- `QRCoder` — 终端显示二维码

## 项目文件结构

```
QqPiGateway/
├── plan.md
├── QqPiGateway.csproj
├── Program.cs                    # 入口：控制台托管
├── appsettings.json              # 配置
├── Auth/
│   └── QrAuthService.cs          # 扫码授权
├── QQ/
│   ├── QqBotClient.cs            # WebSocket 客户端 + 心跳
│   ├── QqApiClient.cs            # REST API 客户端
│   ├── QqAuthClient.cs           # OAuth 2.0 Token 管理
│   └── Models/                   # 消息/事件 DTO
├── Pi/
│   ├── PiRpcClient.cs            # pi RPC 子进程管理
│   └── PiSessionManager.cs       # 多会话管理
└── Gateway/
    └── MessageRouter.cs          # 消息路由 + 调度
```
