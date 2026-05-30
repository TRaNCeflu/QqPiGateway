# pi RPC Protocol Research

Source: pi docs/rpc.md (local: pi --help, `~/.nvm/versions/node/v24.15.0/lib/node_modules/@earendil-works/pi-coding-agent/docs/rpc.md`)

## Key Findings

### Command ↔ Event Flow

```
stdin (commands):  JSONL, one command per line
stdout (events):   JSONL, streamed events + command responses
```

### Commands (to stdin)

| Command | Purpose | Notes |
|---------|---------|-------|
| `{"type":"prompt", "message":"..."}` | Send user message to agent | Returns success=true when accepted; events follow async |
| `{"type":"steer", "message":"..."}` | Queue while agent is streaming | Used during active processing |
| `{"type":"abort"}` | Abort current operation | |
| `{"type":"new_session"}` | Start fresh session | With optional `parentSession` |
| `{"type":"switch_session", "sessionPath":"..."}` | Load different session | |
| `{"type":"get_state"}` | Get session state | Model, streaming status, session ID |

### Events (from stdout)

| Event | When | Contains |
|-------|------|----------|
| `agent_start` | Agent begins processing | |
| `agent_end` | Agent completes | All generated messages |
| `turn_start/turn_end` | LLM turn | Assistant message + tool results |
| `message_start/message_update/message_end` | Per message | Streaming deltas |
| `tool_execution_start/update/end` | Tool execution | Args, partial output, final result |
| `compaction_start/end` | Context compaction | Reason, summary |
| `extension_ui_request` | Extension UI (notify, select) | UI method + params |

### Streaming (message_update)

```json
{"type":"message_update","message":{...},"assistantMessageEvent":{"type":"text_delta","contentIndex":0,"delta":"Hello "}}
```

Delta types: `start`, `text_start`, `text_delta`, `text_end`, `thinking_start/thinking_delta/thinking_end`, `toolcall_start/delta/end`, `done`, `error`

### Session Isolation

- `--session-dir <path>`: Custom session storage directory (per-group/per-user)
- `--no-session`: Ephemeral mode (no persistence)
- Sessions are files, each QQ group/user gets its own file

### Python Example (from docs)

```python
proc = subprocess.Popen(
    ["pi", "--mode", "rpc", "--no-session"],
    stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True
)
# send prompt, read events, collect text_delta
```

### Implications for .NET Gateway

1. **Process management**: `Process` with redirected stdin/stdout
2. **Framing**: read stdout line by line (`\n` delimiter), write stdin line by line
3. **Streaming**: collect `text_delta` events, accumulate into full response
4. **Session isolation**: use `--session-dir` per group/sessionDir group/user_id
5. **Timeout**: can use `get_state` to check if agent is still running, then `abort`
6. **No Node.js readline** — custom LF-based line reader required
