# Quality Guidelines

> Code quality standards for backend development.

---

## Overview

This project follows standard **.NET 8+ / C# 12** conventions with a focus on
**async-first, network-resilient patterns**. The gateway runs continuously,
connects to external services via WebSocket, and manages sub-processes —
reliability is the primary quality concern.

---

## Forbidden Patterns

| Pattern | Why |
|---------|-----|
| `Thread.Sleep()` | Blocks thread pool; use `await Task.Delay()` |
| `Task.Result` / `Task.Wait()` | Deadlock risk in async context |
| `throw Exception` (base class) | Use or derive from specific exception types |
| `Console.WriteLine` | Bypasses structured logging |
| `new WebClient()` | Obsolete; use `HttpClient` (singleton) |
| Hardcoded secrets/URLs | Use `IConfiguration` |
| `var` for primitive types when type is unclear | `var count = 5` is OK; `var result = GetSomething()` is not |

---

## Required Patterns

### Async All the Way

```csharp
// ✅ GOOD
public async Task<QqEvent?> ReadNextEventAsync(CancellationToken ct)
{
    var frame = await _ws.ReceiveAsync(buffer, ct);
    return JsonSerializer.Deserialize<QqEvent>(frame);
}

// ❌ BAD — sync-over-async
public QqEvent? ReadNextEvent()
{
    var task = _ws.ReceiveAsync(buffer, CancellationToken.None);
    return JsonSerializer.Deserialize<QqEvent>(task.Result);
}
```

### HttpClient as Singleton

```csharp
// ✅ GOOD — one HttpClient per API, managed by IHttpClientFactory
services.AddHttpClient<IQqApiClient, QqApiClient>(client =>
{
    client.BaseAddress = new Uri("https://api.sgroup.qq.com");
});
```

### IOptions Pattern for Config

```csharp
// ✅ GOOD
public class PiRpcOptions
{
    public const string Section = "PiRpc";
    public string Path { get; set; } = "pi";
    public int TimeoutSeconds { get; set; } = 30;
}

// Registration
services.Configure<PiRpcOptions>(configuration.GetSection(PiRpcOptions.Section));
```

### CancellationToken Propagation

Every async method that performs I/O must accept and forward `CancellationToken`.

```csharp
public async Task SendMessageAsync(QqMessage message, CancellationToken ct = default)
{
    // ...
    await _httpClient.PostAsync(url, content, ct);
}
```

---

## Testing Requirements

| Layer | Testing Strategy |
|-------|-----------------|
| Auth/ | Unit tests with mocked HTTP handlers |
| QQ/ | Unit tests (mocked WebSocket + HTTP); integration tests optional |
| Pi/ | Unit tests with mocked process wrapper; JSONL framing tests |
| Gateway/ | Integration tests with mocked QQ + Pi layers |

Test framework: **xUnit** + **Moq** (or NSubstitute).

Key behaviors to test:
- WebSocket reconnection (exponential backoff, max retries)
- RPC timeout and recovery
- Message queue ordering
- Session isolation (per-group messages don't leak)

---

## Linting / Static Analysis

Project should enable:
- **`TreatWarningsAsErrors`** in `.csproj`
- **.editorconfig** for consistent formatting (indent size 4, file-scoped namespaces)
- **Roslyn analyzers** shipped with .NET SDK

```xml
<PropertyGroup>
  <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
</PropertyGroup>
```

---

## Code Review Checklist

- [ ] All async methods propagate `CancellationToken`
- [ ] No `Task.Result` / `Task.Wait()` / `Thread.Sleep()`
- [ ] Structured logging (no string interpolation in `Log*` calls)
- [ ] Secrets/config not hardcoded
- [ ] `HttpClient` is managed via `IHttpClientFactory` (not `new HttpClient()`)
- [ ] Exception types are specific (not base `Exception`)
- [ ] No `Console.WriteLine` in production code
- [ ] Proper resource cleanup (`Dispose` / `using` for WebSocket, processes)
- [ ] File-scoped namespaces used (`namespace X.Y;` not `namespace X.Y { }`)
- [ ] Implicit usings enabled in `.csproj`
