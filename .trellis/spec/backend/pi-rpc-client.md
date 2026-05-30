# Pi RPC Client Spec

## Scope

`Pi/PiRpcClient.cs` — manages a `pi --mode rpc` sub-process over JSONL stdin/stdout.
Covers process lifecycle, JSONL protocol, timeout handling, and fault recovery.

## Architecture

```
Gateway (SendPromptAsync)
  │  acquires _executionLock
  ├─ EnsureProcessRunningAsync     ← lazy start + health check
  │    └─ _processLock              ← serializes _process access
  ├─ WriteCommandAsync(prompt)     ← writes JSONL to stdin
  ├─ collector.Task.WaitAsync()    ← waits for agent_end on stdout
  │    └─ ReadLoopAsync             ← background, reads JSONL lines
  └─ _executionLock.Release()
```

### Key Fields

| Field | Type | Purpose |
|-------|------|---------|
| `_process` | `Process?` | The `pi --mode rpc` process handle |
| `_stdinWriter` | `StreamWriter?` | stdin for sending JSONL commands |
| `_stdoutReader` | `StreamReader?` | stdout for reading JSONL events |
| `_readLoopTask` | `Task?` | Background read-loop task |
| `_internalCts` | `CancellationTokenSource?` | Controls read-loop lifetime |
| `_activeCollector` | `ResponseCollector?` | Current prompt's response aggregator |
| `_executionLock` | `SemaphoreSlim(1,1)` | Serializes all SendPromptAsync calls |
| `_processLock` | `SemaphoreSlim(1,1)` | Protects _process from concurrent dispose/start |
| `_lastSessionKey` | `string?` | Session dedup: skips redundant switch_session |
| `_restartCount` | `int` | Crashes since last successful start (max 3) |
| `_lastActivityTicks` | `long` | UTC ticks of last stdout event (stall detection) |

### JSONL Protocol

```
→ stdin:  {"type":"prompt","sessionPath":"...","messages":[...]}
← stdout: {"type":"agent_start"}
← stdout: {"type":"message_start"}
← stdout: {"type":"message_update","assistantMessageEvent":{"type":"text_delta","delta":"..."}}
← stdout: {"type":"message_end"}
← stdout: {"type":"agent_end"}
```

## Known Bug: Second Prompt Hang

**Symptom**: First `SendPromptAsync` after process start succeeds (~7s).
All subsequent prompts hang until timeout (30s+).

**Root Cause** (two factors):

### Factor 1: pi RPC state machine not resetting after agent_end

pi's internal RPC handler processes one `prompt` command, sends `agent_end`,
then its state machine does not reset to accept the next `prompt` via stdin.
The process stays alive (no crash, no exit), but never writes to stdout again.
Gateway's `ReadLoopAsync` hangs on `ReadLineAsync` until timeout.

**Evidence**:
- No `"Unexpected error in pi RPC read loop"` in logs → read loop didn't crash
- No `"pi RPC process exited"` between requests → process alive
- First request works, all subsequent hang → state not reset

### Factor 2: Redundant switch_session calls

Every `SendPromptAsync` previously sent `switch_session(samePath)` before the prompt.
On pi's side, switching to an already-active session may interfere with the
state machine reset, exacerbating the hang.

## Fix Patterns

### Pattern A: Session Deduplication

Skip `switch_session` when the session key matches the last call.

```csharp
// Track last-used session per process instance
private string? _lastSessionKey;

// In SendPromptAsync:
if (!string.IsNullOrEmpty(sessionKey) && sessionKey != _lastSessionKey)
{
    await WriteCommandAsync(PiRpcCommand.SwitchSession(sessionPath), timeoutToken);
    _lastSessionKey = sessionKey;
}

// Reset when process restarts (in StartProcessAsync):
_lastSessionKey = null;
```

### Pattern B: Read Loop Health Check

`EnsureProcessRunningAsync` must detect a dead read loop and restart the process.
All `_process` field access must be under `_processLock` to avoid disposed-object races.

```csharp
private async Task EnsureProcessRunningAsync(CancellationToken ct)
{
    // No lock-free fast path — _process could be disposed by OnProcessExited
    // between _process.Dispose() and _process = null
    await _processLock.WaitAsync(ct);
    try
    {
        if (_process is { HasExited: false } && _readLoopTask is not { IsCompleted: true })
            return;

        var reason = _process is { HasExited: true } or null
            ? "process has exited"
            : "read loop has exited";
        _logger.LogWarning("pi RPC {Reason}, (re)starting process", reason);

        CleanupProcess();
        await StartProcessAsync(ct);
    }
    finally { _processLock.Release(); }
}
```

### Pattern C: Timeout Recovery

When `SendPromptAsync` times out, kill the stale process so the next request
starts fresh. The process is likely in a bad state after a timeout anyway.

```csharp
catch (OperationCanceledException) when (!ct.IsCancellationRequested)
{
    // ... send abort ...
    try { await ShutdownAsync(); } catch { }
    return new PiRpcResponse { TimedOut = true, ... };
}
```

## Anti-patterns

### Don't: Lock-free fast path on _process

```csharp
// ❌ CRASHES: _process may be disposed by OnProcessExited or ShutdownAsync
// between _process.Dispose() and _process = null in CleanupProcess().
// Process.get_HasExited() throws InvalidOperationException on disposed objects.
if (_process is { HasExited: false })
    return;
```

`Process.HasExited` throws `InvalidOperationException` ("No process is associated
with this object") when the Process object has been disposed but the field not yet
set to null. The `is { }` pattern evaluates the property even with null-conditional
syntax when the reference is non-null.

### Don't: Call CleanupProcess() outside _processLock

```csharp
// ❌ ShutdownAsync must acquire _processLock before calling CleanupProcess()
// to serialize with EnsureProcessRunningAsync and OnProcessExited.
public async Task ShutdownAsync()
{
    await _processLock.WaitAsync(CancellationToken.None);
    try { CleanupProcess(); }
    finally { _processLock.Release(); }
}
```

### Don't: Per-request process recycling

❌ **Rejected**: Recycling the pi process after every successful request.
The ~1s overhead per request is manageable but unnecessary when session dedup
and health checks suffice. Reserve full recycle for timeout/crash recovery only.

## Gotchas

> **Warning**: `Process` disposal race. `CleanupProcess()` calls
> `_process.Dispose()` before `_process = null`. Between these two statements,
> any concurrent read of `_process` (even via null-conditional `?.`) gets a
> disposed Process object whose properties throw `InvalidOperationException`.
> Always guard `_process` access with `_processLock`.

> **Warning**: `OnProcessExited` is `async void`. Its synchronous first part
> (exit code, restart count, delay) runs before `_processLock` is acquired.
> The restart (after `await Task.Delay`) races with `EnsureProcessRunningAsync`.
> Both paths eventually converge on a new process, but the race wastes one
> process start. This is acceptable; avoid over-engineering.

> **Warning**: `_internalCts` lifetime. Must use `Interlocked.Exchange` when
> nulling in `ShutdownAsync`, because `OnProcessExited` → `StartProcessAsync`
> creates a new `_internalCts`. Without the exchange, `ShutdownAsync` would
> cancel the new process's read-loop token.

## Process Lifecycle States

```
null (lazy init)
  │
  ▼
StartProcessAsync()
  │  _process = new Process(...)
  │  _internalCts = new CTS
  │  _readLoopTask = ReadLoopAsync(...)
  │  _lastSessionKey = null
  │
  ├── normal exit (ShutdownAsync)
  │    ├── _internalCts?.Cancel() (via Interlocked.Exchange)
  │    ├── stdin.Close()
  │    ├── WaitForExit() or Kill()
  │    └── CleanupProcess() under _processLock
  │
  └── crash (OnProcessExited)
       ├── synchronous part (no lock):
       │   _process?.ExitCode, _restartCount++, await Delay
       └── continuation (under _processLock):
           CleanupProcess() → StartProcessAsync()
```

## Related

- `.trellis/spec/backend/error-handling.md` — PiRpcException conventions
- `Pi/PiRpcClient.cs` — implementation
