using Microsoft.Extensions.Logging;

namespace QqPiGateway.Pi;

/// <summary>
/// Manages pi RPC sessions, mapping QQ groups/users to session keys.
/// Sessions are isolated per group/user via pi's --session-dir and switch_session.
/// </summary>
public class PiRpcSessionManager
{
    private readonly PiRpcClient _rpcClient;
    private readonly ILogger<PiRpcSessionManager> _logger;

    private const string DefaultSessionKey = "default";

    // Idle session tracking for cleanup (if needed)
    private readonly Dictionary<string, DateTimeOffset> _activeSessions = new();

    public PiRpcSessionManager(
        PiRpcClient rpcClient,
        ILogger<PiRpcSessionManager> logger)
    {
        _rpcClient = rpcClient;
        _logger = logger;
    }

    /// <summary>
    /// Send a message to pi, automatically routing to the correct session.
    /// </summary>
    /// <param name="message">The user message text.</param>
    /// <param name="groupId">Optional QQ group ID. If set, session is isolated per group.</param>
    /// <param name="userId">Optional QQ user ID. If set (without group), session is isolated per user.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>pi's response.</returns>
    public async Task<Models.PiRpcResponse> SendMessageAsync(
        string message,
        string? groupId = null,
        string? userId = null,
        CancellationToken ct = default)
    {
        var sessionKey = ResolveSessionKey(groupId, userId);
        TrackSessionUsage(sessionKey);

        _logger.LogDebug(
            "Routing message to session {SessionKey}: {ContentPreview}",
            sessionKey,
            TruncateContent(message, 100));

        var response = await _rpcClient.SendPromptAsync(message, sessionKey, ct);

        return response;
    }

    /// <summary>
    /// Resolve a session key based on group/user context.
    /// Group messages share a session for the group.
    /// Private messages get a per-user session.
    /// If both are null, uses default session.
    /// </summary>
    private static string ResolveSessionKey(string? groupId, string? userId)
    {
        if (!string.IsNullOrEmpty(groupId))
            return $"group/{groupId}";

        if (!string.IsNullOrEmpty(userId))
            return $"user/{userId}";

        return DefaultSessionKey;
    }

    /// <summary>
    /// Track session usage for monitoring.
    /// </summary>
    private void TrackSessionUsage(string sessionKey)
    {
        lock (_activeSessions)
        {
            _activeSessions[sessionKey] = DateTimeOffset.UtcNow;
        }
    }

    /// <summary>
    /// Get count of active (recently used) sessions.
    /// </summary>
    public int ActiveSessionCount
    {
        get
        {
            lock (_activeSessions)
            {
                return _activeSessions.Count;
            }
        }
    }

    /// <summary>
    /// Start a new conversation session.
    /// </summary>
    public async Task NewSessionAsync(CancellationToken ct = default)
    {
        await _rpcClient.NewSessionAsync(ct);
    }

    /// <summary>
    /// Switch the LLM model for the pi process.
    /// </summary>
    public async Task SetModelAndRestartAsync(string provider, string model, CancellationToken ct = default)
    {
        await _rpcClient.SetModelAndRestartAsync(provider, model, ct);
    }

    /// <summary>Current effective provider name.</summary>
    public string CurrentProvider => _rpcClient.EffectiveProvider;

    /// <summary>Current effective model name.</summary>
    public string CurrentModel => _rpcClient.EffectiveModel;

    /// <summary>UTC ticks of the last event received from pi (for stall detection).</summary>
    public long LastActivityTicks => _rpcClient.LastActivityTicks;

    private static string TruncateContent(string? content, int maxLength)
    {
        if (string.IsNullOrEmpty(content)) return "(empty)";
        return content.Length <= maxLength
            ? content.Replace("\n", "\\n")
            : content[..maxLength].Replace("\n", "\\n") + "...";
    }
}
