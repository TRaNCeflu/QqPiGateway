using System.Text.Json.Serialization;

namespace QqPiGateway.Pi.Models;

/// <summary>
/// Base RPC command sent to pi subprocess via stdin.
/// </summary>
public record PiRpcCommand
{
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("message")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; init; }

    [JsonPropertyName("sessionPath")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SessionPath { get; init; }

    /// <summary>Create a prompt command.</summary>
    public static PiRpcCommand Prompt(string message) => new() { Type = "prompt", Message = message };

    /// <summary>Create a steer command.</summary>
    public static PiRpcCommand Steer(string message) => new() { Type = "steer", Message = message };

    /// <summary>Create an abort command.</summary>
    public static PiRpcCommand Abort() => new() { Type = "abort" };

    /// <summary>Create a new_session command.</summary>
    public static PiRpcCommand NewSession() => new() { Type = "new_session" };

    /// <summary>Create a switch_session command.</summary>
    public static PiRpcCommand SwitchSession(string sessionPath) =>
        new() { Type = "switch_session", SessionPath = sessionPath };

    /// <summary>Create a get_state command.</summary>
    public static PiRpcCommand GetState() => new() { Type = "get_state" };
}
