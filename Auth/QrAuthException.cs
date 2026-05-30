namespace QqPiGateway.Auth;

/// <summary>
/// Exception thrown during QR authorization flow failures.
/// </summary>
public class QrAuthException : Exception
{
    /// <summary>Bind task ID, if available.</summary>
    public string? TaskId { get; }

    /// <summary>QQ API retcode, if available.</summary>
    public int? RetCode { get; }

    public QrAuthException(string message, int? retCode, string? taskId = null)
        : base(message)
    {
        RetCode = retCode;
        TaskId = taskId;
    }
}
