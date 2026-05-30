namespace QqPiGateway.Pi;

/// <summary>
/// Exception thrown when pi RPC sub-process fails.
/// </summary>
public class PiRpcException : Exception
{
    /// <summary>Process exit code, if the process terminated.</summary>
    public int? ExitCode { get; }

    /// <summary>How long the operation ran before failure.</summary>
    public TimeSpan? Duration { get; }

    /// <summary>Whether the process should be restarted.</summary>
    public bool ShouldRestart { get; }

    public PiRpcException(string message, int? exitCode = null, TimeSpan? duration = null, bool shouldRestart = true, Exception? inner = null)
        : base(message, inner)
    {
        ExitCode = exitCode;
        Duration = duration;
        ShouldRestart = shouldRestart;
    }
}
