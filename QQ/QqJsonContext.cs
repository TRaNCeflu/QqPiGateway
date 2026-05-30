using System.Text.Json.Serialization;
using QqPiGateway.QQ.Models;

namespace QqPiGateway.QQ;

/// <summary>
/// System.Text.Json source generator context for QQ Bot API models.
/// Provides AOT-ready serialization and reduces runtime reflection.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    WriteIndented = false)]
[JsonSerializable(typeof(QqTokenRequest))]
[JsonSerializable(typeof(QqTokenResponse))]
[JsonSerializable(typeof(QqEvent))]
[JsonSerializable(typeof(QqHelloData))]
[JsonSerializable(typeof(QqReadyData))]
[JsonSerializable(typeof(QqMessagePayload))]
[JsonSerializable(typeof(QqGatewayData))]
[JsonSerializable(typeof(QqSendMessageRequest))]
[JsonSerializable(typeof(QqSendMessageResponse))]
[JsonSerializable(typeof(QqInputNotify))]
internal partial class QqJsonContext : JsonSerializerContext
{
}
