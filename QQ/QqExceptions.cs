namespace QqPiGateway.QQ;

/// <summary>
/// Exception for QQ API communication failures (HTTP errors from REST API calls).
/// </summary>
public class QqApiException : Exception
{
    public int HttpStatusCode { get; }
    public string? ErrorCode { get; }

    public QqApiException(string message, int httpStatusCode, string? errorCode = null, Exception? inner = null)
        : base(message, inner)
    {
        HttpStatusCode = httpStatusCode;
        ErrorCode = errorCode;
    }
}

/// <summary>
/// Exception for WebSocket connection failures.
/// Carries a flag indicating whether the connection should be retried.
/// </summary>
public class QqConnectionException : QqApiException
{
    /// <summary>True if the system should attempt reconnection; false if the error is fatal.</summary>
    public bool ShouldReconnect { get; }

    /// <summary>The WebSocket close code, if applicable.</summary>
    public int? CloseCode { get; }

    public QqConnectionException(string message, bool shouldReconnect, int? closeCode = null, Exception? inner = null)
        : base(message, closeCode ?? 0, inner: inner)
    {
        ShouldReconnect = shouldReconnect;
        CloseCode = closeCode;
    }
}
