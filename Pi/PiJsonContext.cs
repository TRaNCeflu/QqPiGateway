using System.Text.Json.Serialization;
using QqPiGateway.Pi.Models;

namespace QqPiGateway.Pi;

/// <summary>
/// System.Text.Json source generator context for pi RPC models.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    WriteIndented = false)]
[JsonSerializable(typeof(PiRpcCommand))]
[JsonSerializable(typeof(PiRpcEvent))]
[JsonSerializable(typeof(PiRpcMessage))]
[JsonSerializable(typeof(PiRpcAssistantEvent))]
[JsonSerializable(typeof(PiRpcErrorInfo))]
internal partial class PiJsonContext : JsonSerializerContext
{
}
