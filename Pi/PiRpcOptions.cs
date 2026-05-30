namespace QqPiGateway.Pi;

/// <summary>
/// Configuration options for pi RPC sub-process.
/// Maps to the "PiRpc" section in appsettings.json.
/// </summary>
public class PiRpcOptions
{
    public const string Section = "PiRpc";

    /// <summary>Path to the pi CLI executable. Default: "pi".</summary>
    public string Path { get; set; } = "pi";

    /// <summary>Timeout for normal prompts, in seconds. Default: 120.
    /// Can be safely set long because stall detection sends a comfort
    /// reply to the user after 10s of inactivity.</summary>
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>Timeout for long/complex prompts, in seconds. Default: 300.</summary>
    public int LongTaskTimeoutSeconds { get; set; } = 300;

    /// <summary>Custom session directory. Empty = use pi default.</summary>
    public string SessionDir { get; set; } = "";

    /// <summary>LLM provider name. Default: "claude".</summary>
    public string Provider { get; set; } = "claude";

    /// <summary>Model name. Default: "claude-sonnet-4-20250514".</summary>
    public string Model { get; set; } = "claude-sonnet-4-20250514";

    /// <summary>Get the short message timeout as TimeSpan.</summary>
    public TimeSpan Timeout => TimeSpan.FromSeconds(TimeoutSeconds);

    /// <summary>Get the long message timeout as TimeSpan.</summary>
    public TimeSpan LongTaskTimeout => TimeSpan.FromSeconds(LongTaskTimeoutSeconds);

    /// <summary>Character count threshold for long task detection. Default: 200.</summary>
    public int LongTaskCharThreshold { get; set; } = 200;
}
