using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QqPiGateway.Pi;

namespace QqPiGateway.Pi;

/// <summary>
/// Extension methods for registering pi RPC services into DI.
/// </summary>
public static class PiServiceCollectionExtensions
{
    /// <summary>
    /// Register pi RPC services (PiRpcClient, PiRpcSessionManager).
    /// Reads PiRpc configuration from appsettings.json.
    /// </summary>
    public static IServiceCollection AddPiRpc(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Register options from configuration
        services.Configure<PiRpcOptions>(configuration.GetSection(PiRpcOptions.Section));

        // Register PiRpcClient as singleton (single process)
        services.AddSingleton<PiRpcClient>();

        // Register session manager
        services.AddSingleton<PiRpcSessionManager>();

        return services;
    }
}
