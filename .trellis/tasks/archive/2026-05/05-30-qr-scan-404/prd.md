# 扫描二维码提示404

## Goal

修复 QQ Bot 扫码授权流程中，二维码指向的 URL 返回 404 的问题，让扫码授权可以正常工作。

## What I already know

### Bug 现象
运行 `QrAuthService.AuthorizeAsync()` 后，生成的二维码保存为 PNG 文件并在终端显示。用户用 QQ 手机端扫描二维码后，QQ 内置浏览器打开 URL 时显示 404 页面。

### 根因分析
`QrAuthService.cs` 中第 31 行定义的二维码 URL 模板为：
```csharp
private const string QrUrlTemplate = "https://q.qq.com/bot/bind?task_id={0}";
```

经测试，该 URL 返回 HTTP 404：
```
GET https://q.qq.com/bot/bind?task_id=test → 404 Not Found
```

### 调查发现

1. **API 后端仍正常运行**：
   - `POST https://q.qq.com/lite/create_bind_task` → 返回 `{"msg": "key 不能为空", "retcode": 30001}`（正常运行）
   - `POST https://q.qq.com/lite/poll_bind_result` → 正常运行

2. **官方 SDK 不再使用扫码授权**：
   - QQ Bot 官方 Go SDK（botgo）、Python SDK（botpy）、Node.js SDK（bot-node-sdk）均没有实现扫码授权流程
   - 官方文档已移除扫码授权相关页面，所有文档仅展示 AppID + AppSecret 直接配置方式

3. **Hermes Gateway 也使用直接配置**：
   - `zhaoxuya520/hermes-agent-qq-gateway` 通过 `QQBOT_APP_ID` + `QQBOT_CLIENT_SECRET` 环境变量直接配置
   - 无扫码授权流程

4. **`q.qq.com` 页面路由变化**：
   - `https://q.qq.com/bot/` → 200（Next.js SPA，重定向到主站 `/#/`）
   - `https://q.qq.com/bot/bind` → 404
   - SPA 内没有 `/bind` 或 `/bot/bind` 路由

## Requirements (已实现)

- [x] 移除扫码授权流程（QrAuthService.cs + QRCoder 依赖）
- [x] 改为从 auth.json > appsettings.json > 控制台提示输入 三级优先顺序获取凭据
- [x] 凭据持久化到 `~/.qqpi/auth.json`，避免每次输入

## Acceptance Criteria (已满足)

- [x] 用户不会再看到 404 错误页
- [x] 用户通过配置 AppID + ClientSecret 即可正常使用
- [x] `dotnet build` 通过，0 error / 0 warning
- [x] 所有 40 个测试通过

## Definition of Done

- [x] Build succeeds
- [x] Tests pass

## Technical Notes

### 改动文件

| 文件 | 改动 |
|------|------|
| `Auth/QrAuthService.cs` | 重写：移除了所有扫码授权代码（AuthorizeAsync、CreateBindTask、DisplayQrCode、PollBindResult、DecryptClientSecret 等）；保留 LoadExistingCredentialAsync + 新增 SaveCredentialAsync |
| `Auth/QrAuthException.cs` | 删除（不再使用） |
| `Program.cs` | 重写 `GetCredentialAsync`：优先检查 `~/.qqpi/auth.json` → 再检查 `appsettings.json` → 最后提示用户输入 |
| `QqPiGateway.csproj` | 移除 `QRCoder` 依赖 |
| `qr-*.png` | 删除旧的二维码图片 |

### 凭据获取优先级

1. **`~/.qqpi/auth.json`** — 已持久化的凭据，自动加载
2. **`appsettings.json` → `QQ:AppId` / `QQ:ClientSecret`** — 配置文件
3. **用户控制台输入** — 交互式提示，输入后自动保存到 auth.json

### 未改动
- `QqAuthClient.cs` / `QqBotClient.cs` — 核心 QQ Bot 连接逻辑不变
- `QqCredential.cs` — 凭据数据模型不变
- `AuthJsonContext` — JSON 序列化保持 `snake_case` 格式
