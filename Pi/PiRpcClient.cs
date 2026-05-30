using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QqPiGateway.Pi.Models;

namespace QqPiGateway.Pi;

/// <summary>
/// Manages a pi --mode rpc sub-process, handling JSONL protocol communication.
/// Provides prompt submission with streaming text_delta aggregation, timeout handling,
/// automatic process restart (exponential backoff, max 3), and graceful shutdown.
/// </summary>
public class PiRpcClient : IAsyncDisposable
{
    private readonly ILogger<PiRpcClient> _logger;
    private readonly PiRpcOptions _options;

    // Process management
    private Process? _process;
    private StreamWriter? _stdinWriter;
    private StreamReader? _stdoutReader;
    private Task? _readLoopTask;
    private CancellationTokenSource? _internalCts;
    private bool _disposed;

    // Concurrency
    private readonly SemaphoreSlim _executionLock = new(1, 1);
    private readonly SemaphoreSlim _processLock = new(1, 1);

    // Response aggregation
    private volatile ResponseCollector? _activeCollector;

    // Restart tracking
    private int _restartCount;
    private const int MaxRestartAttempts = 3;
    private static readonly TimeSpan BaseRestartDelay = TimeSpan.FromSeconds(1);

    // Shutdown
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(5);

    public PiRpcClient(
        IOptions<PiRpcOptions> options,
        ILogger<PiRpcClient> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Send a prompt to pi and wait for the complete response.
    /// Starts the pi process on first call (lazy start).
    /// </summary>
    /// <param name="message">User message text.</param>
    /// <param name="sessionKey">Optional session key for switch_session. Format: "group/{groupId}" or "user/{userId}".</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Aggregated response from pi.</returns>
    public async Task<PiRpcResponse> SendPromptAsync(
        string message,
        string? sessionKey = null,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _executionLock.WaitAsync(ct);
        try
        {
            await EnsureProcessRunningAsync(ct);

            // Determine timeout based on message length
            var timeout = message.Length < _options.LongTaskCharThreshold
                ? _options.Timeout
                : _options.LongTaskTimeout;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);
            var timeoutToken = timeoutCts.Token;

            // Switch session if provided
            if (!string.IsNullOrEmpty(sessionKey))
            {
                var sessionPath = ResolveSessionPath(sessionKey);
                await WriteCommandAsync(PiRpcCommand.SwitchSession(sessionPath), timeoutToken);
                _logger.LogDebug("Switched to session {SessionPath}", sessionPath);
            }

            // Set up response collector
            var startTime = DateTimeOffset.UtcNow;
            var collector = new ResponseCollector();
            _activeCollector = collector;

            try
            {
                // Send prompt
                _logger.LogDebug("Sending prompt to pi ({CharCount} chars)", message.Length);
                await WriteCommandAsync(PiRpcCommand.Prompt(message), timeoutToken);

                // Wait for completion
                var response = await collector.Task.WaitAsync(timeoutToken);

                _logger.LogInformation(
                    "Received response from pi: {ChunkCount} chunks, {CharCount} chars, {DurationMs}ms",
                    response.ChunkCount,
                    response.Text.Length,
                    (DateTimeOffset.UtcNow - startTime).TotalMilliseconds);

                return response;
            }
            catch (TimeoutException) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(
                    "Prompt timed out after {Timeout}s, sending abort",
                    timeout.TotalSeconds);

                // Send abort (best-effort, don't wait)
                try { await WriteCommandAsync(PiRpcCommand.Abort(), CancellationToken.None); }
                catch { /* ignore abort errors */ }

                return new PiRpcResponse
                {
                    Text = string.Empty,
                    TimedOut = true,
                    Duration = DateTimeOffset.UtcNow - startTime,
                    ChunkCount = collector.ChunkCount
                };
            }
            finally
            {
                _activeCollector = null;
            }
        }
        finally
        {
            _executionLock.Release();
        }
    }

    /// <summary>
    /// Ensure the pi process is running. Starts it if needed (lazy start).
    /// </summary>
    private async Task EnsureProcessRunningAsync(CancellationToken ct)
    {
        if (_process is { HasExited: false })
            return;

        await _processLock.WaitAsync(ct);
        try
        {
            // Double-check after acquiring lock
            if (_process is { HasExited: false })
                return;

            await StartProcessAsync(ct);
        }
        finally
        {
            _processLock.Release();
        }
    }

    /// <summary>
    /// Start the pi --mode rpc process.
    /// </summary>
    private async Task StartProcessAsync(CancellationToken ct)
    {
        // Build process arguments
        var args = new List<string>
        {
            "--mode", "rpc",
            "--provider", _options.Provider,
            "--model", _options.Model
        };

        if (!string.IsNullOrEmpty(_options.SessionDir))
        {
            args.Add("--session-dir");
            args.Add(_options.SessionDir);
        }

        var psi = new ProcessStartInfo
        {
            FileName = _options.Path,
            Arguments = string.Join(" ", args),
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        _logger.LogInformation(
            "Starting pi --mode rpc process: {Path} {Args}",
            _options.Path,
            string.Join(" ", args));

        _process = new Process { StartInfo = psi };
        _process.EnableRaisingEvents = true;
        _process.Exited += OnProcessExited;

        try
        {
            _process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            _logger.LogError(ex, "Failed to start pi process at {Path}", _options.Path);
            throw new PiRpcException(
                $"Failed to start pi process: {ex.Message}. Make sure '{_options.Path}' is installed and on PATH.",
                shouldRestart: false,
                inner: ex);
        }

        _stdinWriter = new StreamWriter(_process.StandardInput.BaseStream, Encoding.UTF8)
        {
            AutoFlush = true,
            NewLine = "\n"
        };
        _stdoutReader = _process.StandardOutput;

        // Log stderr asynchronously
        var stderrTask = ReadStderrAsync(_process.StandardError, ct);

        // Start read loop for stdout JSONL
        _internalCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _readLoopTask = ReadLoopAsync(_internalCts.Token);

        // Wait for agent_start event to confirm process is ready
        await WaitForAgentStartAsync(_internalCts.Token);

        _restartCount = 0; // Reset restart counter on successful start
        _logger.LogInformation("pi RPC process started (PID: {Pid})", _process.Id);
    }

    /// <summary>
    /// Read loop that continuously reads JSONL lines from stdout.
    /// Routes events to the active response collector.
    /// </summary>
    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var buffer = new StringBuilder();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await _stdoutReader!.ReadLineAsync(ct);

                if (line is null)
                {
                    // stdout closed → process exited
                    _logger.LogWarning("pi RPC process stdout closed");
                    break;
                }

                // Skip empty lines
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                try
                {
                    var evt = JsonSerializer.Deserialize(line, PiJsonContext.Default.PiRpcEvent);
                    if (evt is null)
                    {
                        _logger.LogTrace("Skipped non-JSONL line from pi stdout");
                        continue;
                    }

                    await HandleEventAsync(evt);
                }
                catch (JsonException ex)
                {
                    _logger.LogWarning(ex, "Failed to parse JSONL from pi stdout: {Line}", Truncate(line, 200));
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Graceful shutdown
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in pi RPC read loop");
        }
    }

    /// <summary>
    /// Handle a single RPC event from pi.
    /// </summary>
    private Task HandleEventAsync(PiRpcEvent evt)
    {
        switch (evt.Type)
        {
            case PiRpcEventTypes.AgentStart:
                _logger.LogDebug("pi agent started");
                break;

            case PiRpcEventTypes.AgentEnd:
                _logger.LogDebug("pi agent ended");
                _activeCollector?.TrySetCompleted();
                break;

            case PiRpcEventTypes.TurnStart:
            case PiRpcEventTypes.TurnEnd:
            case PiRpcEventTypes.MessageStart:
            case PiRpcEventTypes.MessageEnd:
                // These are informational; we only care about text_delta content
                break;

            case PiRpcEventTypes.MessageUpdate when evt.IsTextDelta:
                var delta = evt.AssistantMessageEvent!.Delta!;
                _activeCollector?.AppendDelta(delta);
                break;

            case PiRpcEventTypes.Error:
                var errorMsg = evt.Error?.Message ?? "Unknown pi RPC error";
                _logger.LogError("pi RPC error: {Error}", errorMsg);
                _activeCollector?.TrySetException(new PiRpcException(errorMsg));
                break;

            default:
                _logger.LogTrace("Unhandled pi RPC event type: {Type}", evt.Type);
                break;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Write a command to the pi process stdin.
    /// </summary>
    private async Task WriteCommandAsync(PiRpcCommand cmd, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(cmd, PiJsonContext.Default.PiRpcCommand);

        _logger.LogTrace("Sending command to pi: {Command}", Truncate(json, 200));

        try
        {
            await _stdinWriter!.WriteLineAsync(json.AsMemory(), ct);
        }
        catch (ObjectDisposedException)
        {
            throw new PiRpcException("Cannot write to pi process: stdin is closed", shouldRestart: true);
        }
        catch (InvalidOperationException ex)
        {
            throw new PiRpcException($"Cannot write to pi process: {ex.Message}", shouldRestart: true);
        }
    }

    /// <summary>
    /// Wait for the agent_start event to confirm pi is ready.
    /// </summary>
    private async Task WaitForAgentStartAsync(CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(15));

        // Read lines until we see agent_start or timeout
        while (!cts.Token.IsCancellationRequested)
        {
            var line = await _stdoutReader!.ReadLineAsync(cts.Token);
            if (line is null)
                throw new PiRpcException("pi process exited before sending agent_start", shouldRestart: true);

            if (string.IsNullOrWhiteSpace(line))
                continue;

            try
            {
                var evt = JsonSerializer.Deserialize(line, PiJsonContext.Default.PiRpcEvent);
                if (evt?.Type == PiRpcEventTypes.AgentStart)
                {
                    _logger.LogInformation("pi agent_start received — process is ready");
                    return;
                }
            }
            catch (JsonException)
            {
                // Ignore non-JSON output during startup
            }
        }

        throw new PiRpcException("Timed out waiting for agent_start from pi", shouldRestart: true);
    }

    /// <summary>
    /// Read stderr asynchronously (logging only).
    /// </summary>
    private async Task ReadStderrAsync(StreamReader stderrReader, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await stderrReader.ReadLineAsync(ct);
                if (line is null) break;
                _logger.LogTrace("pi stderr: {Stderr}", line);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Handle process exit event with automatic restart.
    /// </summary>
    private async void OnProcessExited(object? sender, EventArgs e)
    {
        if (_disposed) return;

        var exitCode = _process?.ExitCode;
        _logger.LogWarning("pi RPC process exited with code {ExitCode}", exitCode);

        // Notify active collector of failure
        _activeCollector?.TrySetException(
            new PiRpcException($"pi process exited unexpectedly (code: {exitCode})", exitCode, shouldRestart: true));

        _restartCount++;

        if (_restartCount > MaxRestartAttempts)
        {
            _logger.LogError(
                "pi RPC process has crashed {Count} times, not restarting",
                _restartCount - 1);
            return;
        }

        var delay = TimeSpan.FromSeconds(Math.Min(
            BaseRestartDelay.TotalSeconds * Math.Pow(2, _restartCount - 1),
            4));

        _logger.LogInformation(
            "Restarting pi RPC process in {Delay}s (attempt {Attempt}/{MaxAttempts})",
            delay.TotalSeconds,
            _restartCount,
            MaxRestartAttempts);

        await Task.Delay(delay);

        try
        {
            _processLock.Wait();
            CleanupProcess();
            await StartProcessAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to restart pi RPC process");
        }
        finally
        {
            _processLock.Release();
        }
    }

    /// <summary>
    /// Resolve session path for a given session key.
    /// </summary>
    private string ResolveSessionPath(string sessionKey)
    {
        var baseDir = string.IsNullOrEmpty(_options.SessionDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".pi", "sessions")
            : _options.SessionDir;

        // Sanitize session key for file system
        var safeKey = sessionKey
            .Replace('/', '_')
            .Replace('\\', '_')
            .Replace(':', '_');

        return Path.Combine(baseDir, $"{safeKey}.json");
    }

    /// <summary>
    /// Clean up process resources.
    /// </summary>
    private void CleanupProcess()
    {
        _stdinWriter?.Dispose();
        _stdoutReader?.Dispose();
        _process?.Dispose();
        _stdinWriter = null;
        _stdoutReader = null;
        _process = null;
    }

    /// <summary>
    /// Gracefully shutdown the pi RPC process.
    /// Sends EOF to stdin, waits for exit, then kills if needed.
    /// </summary>
    public async Task ShutdownAsync()
    {
        if (_disposed) return;
        _logger.LogInformation("Shutting down pi RPC process");

        _internalCts?.Cancel();

        if (_process is { HasExited: false })
        {
            try
            {
                // Send EOF to stdin for graceful shutdown
                _stdinWriter?.Close();
            }
            catch { /* ignore */ }

            // Wait for process to exit
            try
            {
                if (!_process.WaitForExit((int)ShutdownTimeout.TotalMilliseconds))
                {
                    _logger.LogWarning("pi RPC process did not exit gracefully, killing");
                    _process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during pi process shutdown");
            }
        }

        CleanupProcess();

        _logger.LogInformation("pi RPC process shut down");
    }

    /// <summary>
    /// Truncate a string for logging purposes.
    /// </summary>
    private static string Truncate(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return value;
        return value.Length <= maxLength ? value : value[..maxLength] + "...";
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        await ShutdownAsync();
        _executionLock.Dispose();
        _processLock.Dispose();
        _internalCts?.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Internal collector for aggregating streaming text_delta responses.
    /// </summary>
    private class ResponseCollector
    {
        private readonly StringBuilder _textBuilder = new();
        private readonly TaskCompletionSource<PiRpcResponse> _tcs = new();
        private int _chunkCount;
        private bool _completed;

        public Task<PiRpcResponse> Task => _tcs.Task;
        public int ChunkCount => _chunkCount;

        public void AppendDelta(string delta)
        {
            if (!_completed)
            {
                _textBuilder.Append(delta);
                _chunkCount++;
            }
        }

        public void TrySetCompleted()
        {
            if (_completed) return;
            _completed = true;

            _tcs.TrySetResult(new PiRpcResponse
            {
                Text = _textBuilder.ToString(),
                ChunkCount = _chunkCount
            });
        }

        public void TrySetException(Exception ex)
        {
            if (_completed) return;
            _completed = true;
            _tcs.TrySetException(ex);
        }
    }
}
