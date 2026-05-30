# Database Guidelines

> Database patterns and conventions for this project.

---

## Overview

**This project currently has NO database dependency.**

The QqPiGateway is a stateless gateway that bridges QQ Bot API and pi RPC
sub-processes. Persistent state (QQ credentials, session tokens) is stored
in **local files**, not a relational database:

| Data | Storage | Format |
|------|---------|--------|
| QQ AppID + encrypted Secret | `~/.qqpi/auth.json` | JSON file |
| pi session state | `--session-dir` per session | pi-managed directory |

If a database is introduced in the future (e.g., SQLite for message history /
analytics), these guidelines should be revisited.

---

## Current Persistence Patterns

### Auth Credentials

```csharp
// Auth/QrAuthService.cs — after successful QR scan
var credential = new QqCredential
{
    AppId = botAppId,
    EncryptedSecret = encryptedSecret,
    UserOpenId = userOpenId,
    CreatedAt = DateTimeOffset.UtcNow
};

var json = JsonSerializer.Serialize(credential, SourceGenerationContext.Default.QqCredential);
await File.WriteAllTextAsync(authStoragePath, json);
```

### Config

Configuration comes from `appsettings.json` + environment variables via
the standard `IConfiguration` pattern:

```csharp
// PiRpcOptions bound from IConfiguration section "PiRpc"
services.Configure<PiRpcOptions>(configuration.GetSection("PiRpc"));
```

---

## When Adding a Database (Future Considerations)

- Prefer **SQLite** for embedded use (no server process needed).
- Use **Dapper** over Entity Framework Core for simple query needs;
  use EF Core only if complex relational queries or migrations are required.
- Migrations should be idempotent and checked into version control.
- Connection strings live in `appsettings.json` / user secrets, never hardcoded.

---

## Common Mistakes

- Storing secrets in `appsettings.json` — use `dotnet user-secrets` in dev,
  environment variables or a vault in production.
- Blocking on I/O in async context — always use `await` / `ValueTask` for
  file and network operations.
