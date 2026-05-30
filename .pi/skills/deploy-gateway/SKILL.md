---
name: deploy-gateway
description: "部署 QqPiGateway 到 macOS。发布单文件可执行程序、配置 appsettings.json、管理后台服务。使用场景：首次部署、更新版本、迁移到新机器。"
---

# QqPiGateway macOS 部署流程

## 目录结构（目标机器）

```
~/customApplication/qqpi/
├── QqPiGateway              ← 单文件可执行程序 (约 74M)
├── appsettings.json         ← 配置文件（手动维护）
├── logs/                    ← Serilog 日志（自动按天滚动）
│   └── gateway-YYYYMMDD.log
└── com.qqpi.gateway.plist   ← launchd 服务配置（可选）
```

凭据文件：`~/.qqpi/auth.json`（首次启动时自动创建）

---

## 1. 发布

在**开发机**上执行：

```bash
# macOS arm64 自包含单文件发布
dotnet publish -c Release -r osx-arm64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -o ~/customApplication/qqpi
```

参数说明：
| 参数 | 说明 |
|------|------|
| `-c Release` | 发布模式 |
| `-r osx-arm64` | 目标运行时（Apple Silicon） |
| `--self-contained true` | 自包含，目标机器无需安装 .NET |
| `-p:PublishSingleFile=true` | 打包为单文件 |
| `-o <path>` | 输出目录 |

发布后删除调试符号文件（可选）：
```bash
rm ~/customApplication/qqpi/QqPiGateway.pdb
```

---

## 2. 配置 appsettings.json

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft": "Warning",
      "Microsoft.Hosting.Lifetime": "Information"
    }
  },
  "PiRpc": {
    "Path": "pi",
    "TimeoutSeconds": 30,
    "LongTaskTimeoutSeconds": 120,
    "SessionDir": "",
    "Provider": "deepseek",
    "Model": "deepseek-v4-pro"
  },
  "QQ": {
    "AppId": "",
    "ClientSecret": ""
  }
}
```

> 如果已有 `~/.qqpi/auth.json`，`QQ:AppId` 和 `QQ:ClientSecret` 可为空（优先读取 auth.json）。

### 环境变量覆盖

`Host.CreateDefaultBuilder` 自动加载环境变量，可覆盖配置：

```bash
export QQ__AppId="your_app_id"
export QQ__ClientSecret="your_secret"
export PiRpc__Model="deepseek-v4-flash"
```

格式：`Section__Key`（双下划线）。

---

## 3. 首次启动（获取凭据）

```bash
cd ~/customApplication/qqpi
./QqPiGateway
```

如果 `~/.qqpi/auth.json` 不存在且 `appsettings.json` 中 `QQ:AppId` 为空，程序会提示输入：

```
╔══════════════════════════════════════════════╗
║   QQ Bot 凭据未配置                          ║
║                                              ║
║  请先在 QQ 开放平台 (https://q.qq.com)       ║
║  创建机器人后获得 AppID 和 ClientSecret。     ║
╚══════════════════════════════════════════════╝

请输入 AppID: <输入>
请输入 ClientSecret: <输入>
```

输入后自动保存到 `~/.qqpi/auth.json`，下次启动自动加载。

---

## 4. 后台运行

### 方式 A：launchd 服务（推荐）

**创建 plist**（`com.qqpi.gateway.plist`）：

```xml
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN"
  "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>Label</key>
    <string>com.qqpi.gateway</string>
    <key>ProgramArguments</key>
    <array>
        <string>/Users/trance/customApplication/qqpi/QqPiGateway</string>
    </array>
    <key>WorkingDirectory</key>
    <string>/Users/trance/customApplication/qqpi</string>
    <key>StandardOutPath</key>
    <string>/Users/trance/customApplication/qqpi/logs/stdout.log</string>
    <key>StandardErrorPath</key>
    <string>/Users/trance/customApplication/qqpi/logs/stderr.log</string>
    <key>EnvironmentVariables</key>
    <dict>
        <key>HOME</key>
        <string>/Users/trance</string>
    </dict>
</dict>
</plist>
```

> 去掉 `RunAtLoad` 和 `KeepAlive` 则不开机自启。

**管理命令：**

```bash
# 启动
launchctl load ~/Library/LaunchAgents/com.qqpi.gateway.plist

# 停止
launchctl unload ~/Library/LaunchAgents/com.qqpi.gateway.plist

# 查看状态
launchctl list com.qqpi.gateway

# 查看日志
cat ~/customApplication/qqpi/logs/stdout.log
cat ~/customApplication/qqpi/logs/gateway-$(date +%Y%m%d).log
```

### 方式 B：nohup

```bash
cd ~/customApplication/qqpi
nohup ./QqPiGateway > logs/stdout.log 2>&1 &
```

### 方式 C：tmux

```bash
brew install tmux
cd ~/customApplication/qqpi
tmux new -s qqpi
./QqPiGateway
# Ctrl+B, D → detach
# tmux attach -t qqpi → 重新连接
```

---

## 5. 更新版本

```bash
# 1. 开发机上拉取代码、发布
cd ~/codeProjects/QqPiGateway
git pull
dotnet publish -c Release -r osx-arm64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -o ~/customApplication/qqpi
rm ~/customApplication/qqpi/QqPiGateway.pdb

# 2. 如果用了 launchd，先停服务再重启
launchctl unload ~/Library/LaunchAgents/com.qqpi.gateway.plist
launchctl load ~/Library/LaunchAgents/com.qqpi.gateway.plist
```

> `appsettings.json` 不会被覆盖（`.csproj` 中 `CopyToOutputDirectory=PreserveNewest` 仅在文件不存在时拷贝）。如需更新配置，手动编辑。

---

## 6. 内置命令

程序运行后，通过 QQ 发送给机器人：

| 命令 | 说明 |
|------|------|
| `/help` | 显示所有可用命令 |
| `/model` | 查看当前模型 |
| `/model <名称>` | 切换模型（如 `deepseek-v4-flash`） |
| `/new` | 重置会话，开始新对话 |
| `/status` | 查看运行状态 |
| `/ping` | 连通性测试 |

---

## 7. 日志文件

| 文件 | 说明 |
|------|------|
| `logs/gateway-YYYYMMDD.log` | Serilog 结构化日志，按天滚动，保留 30 天 |
| `logs/stdout.log` | launchd stdout（仅 launchd 模式） |
| `logs/stderr.log` | launchd stderr（仅 launchd 模式） |
| `~/.qqpi/auth.json` | QQ Bot 凭据 |
