using Microsoft.Extensions.DependencyInjection;

namespace QqPiGateway.Auth;

/// <summary>
/// Extension methods for registering QR authorization services.
/// </summary>
public static class QrAuthServiceExtensions
{
    /// <summary>
    /// Register QR authorization services into the DI container.
    /// </summary>
    public static IServiceCollection AddQrAuth(this IServiceCollection services)
    {
        services.AddSingleton<QrAuthService>();
        return services;
    }
}
