using QqPiGateway.Gateway;
using QqPiGateway.QQ.Models;
using Xunit;

namespace QqPiGateway.Tests;

/// <summary>
/// Smoke tests for MessageRouter (orchestration layer).
/// Full mock testing requires interfaces — currently validated via integration.
/// </summary>
public class MessageRouterTests
{
    [Fact]
    public void RouteMessageAsync_Signature_ShouldAcceptCorrectTypes()
    {
        // This validates the method signature
        var method = typeof(MessageRouter).GetMethod("RouteMessageAsync");
        Assert.NotNull(method);

        var parameters = method.GetParameters();
        Assert.Equal(4, parameters.Length);
        Assert.Equal(typeof(string), parameters[0].ParameterType);
        Assert.Equal(typeof(QqMessagePayload), parameters[1].ParameterType);
        Assert.Equal(typeof(string), parameters[2].ParameterType); // nullable
        Assert.Equal(typeof(CancellationToken), parameters[3].ParameterType);
    }
}
