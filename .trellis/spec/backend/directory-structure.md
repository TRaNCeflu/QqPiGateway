# Directory Structure

> How backend code is organized in this project.

---

## Overview

This is a **.NET 8+ ASP.NET Core** console-hosted gateway application.
The project bridges **QQ Bot API** (official WebSocket + REST) with **pi coding agent** (RPC mode).
There is no traditional web API layer — instead, the app maintains outbound WebSocket connections
and manages pi sub-processes.

---

## Directory Layout

```
QqPiGateway/
├── Program.cs                    # Entry: Host.CreateDefaultBuilder + service registration
├── appsettings.json              # Configuration (QQ credentials, pi path, log levels)
├── QqPiGateway.csproj            # SDK-style project file
│
├── Auth/                         # QR-code authorization flow
│   ├── QrAuthService.cs          # Create bind task → poll → decrypt secret
│   └── QrAuthServiceExtensions.cs# DI extension methods (IServiceCollection)
│
├── QQ/                           # QQ Bot API integration
│   ├── QqBotClient.cs            # WebSocket client (connection, heartbeat, reconnect)
│   ├── QqApiClient.cs            # REST API client (send messages, gateway info)
│   ├── QqAuthClient.cs           # OAuth 2.0 token management
│   └── Models/                   # Message/event DTOs
│       ├── QqEvent.cs            # WebSocket event envelope
│       ├── QqMessage.cs          # Message content models
│       └── QqAuthToken.cs        # Access token response
│
├── Pi/                           # pi coding agent integration
│   ├── PiRpcClient.cs            # pi --mode rpc sub-process management
│   ├── PiRpcOptions.cs           # Configuration POCO
│   └── PiSessionManager.cs       # Multi-session (per-group/per-user) isolation
│
└── Gateway/                      # Orchestration
    └── MessageRouter.cs          # Message dispatch + queue + rate limiting
```

---

## Module Organization

| Module | Responsibility | Key Patterns |
|--------|---------------|--------------|
| `Auth/` | QR-code authorization | Http polling, AES-GCM decryption |
| `QQ/` | QQ Bot protocol layer | WebSocket client, REST client, OAuth |
| `Pi/` | pi sub-process bridge | Process management, JSONL framing |
| `Gateway/` | Message orchestration | Queue, routing, session management |
| Root (`.cs`) | Entry point, DI, config | Hosted service |

Rules:
- Each module gets its own directory.
- Dependencies flow **inward**: `Gateway/` → `QQ/` + `Pi/`; `QQ/` does NOT reference `Pi/`.
- Shared DTOs live inside the module they belong to (`QQ/Models/`), not a shared folder.
- Extension methods for DI registration live in the same module directory, suffixed with `*Extensions.cs`.

---

## Naming Conventions

| Item | Convention | Example |
|------|-----------|---------|
| Namespaces | `QqPiGateway.<Module>` | `QqPiGateway.QQ`, `QqPiGateway.QQ.Models` |
| Classes (services) | PascalCase, descriptive noun | `QqBotClient`, `MessageRouter` |
| Classes (DTOs) | PascalCase, `Qq` prefix for QQ models | `QqEvent`, `QqMessage` |
| Interfaces | `I` prefix, PascalCase | `IQqApiClient` |
| Files | Match class name exactly | `QqBotClient.cs` |
| Extensions | `*Extensions.cs` | `QrAuthServiceExtensions.cs` |
| Options/Config | `*Options.cs` | `PiRpcOptions.cs` |

---

## Examples

- `QqBotClient.cs` — WebSocket client with automatic reconnection logic
- `MessageRouter.cs` — message dispatch and queue management

(File paths relative to project root.)
