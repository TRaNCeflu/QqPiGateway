using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QqPiGateway.Auth;

namespace QqPiGateway.QQ;

/// <summary>
/// Extension methods for registering QQ Bot API services into DI.
/// </summary>
public static class QqServiceCollectionExtensions
{
    /// <summary>
    /// Register QQ Bot API services (auth, WebSocket client, REST API client).
    /// Requires <see cref="QqCredential"/> to be already available (from QR auth or config).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="credential">QQ Bot credentials (AppId + ClientSecret).</param>
    public static IServiceCollection AddQqBot(
        this IServiceCollection services,
        QqCredential credential)
    {
        ArgumentNullException.ThrowIfNull(credential);

        // QqAuthClient — OAuth token management
        services.AddSingleton(sp =>
        {
            var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
            var logger = sp.GetRequiredService<ILogger<QqAuthClient>>();
            return new QqAuthClient(
                httpClientFactory,
                logger,
                credential.AppId,
                credential.ClientSecret);
        });

        // QqApiClient — REST API message sending
        services.AddSingleton<QqApiClient>();

        // QqBotClient — WebSocket client
        services.AddSingleton<QqBotClient>();

        return services;
    }

    /// <summary>
    /// Register QQ Bot API services using credentials from configuration.
    /// Looks in the "QQ" section for AppId and ClientSecret.
    /// </summary>
    public static IServiceCollection AddQqBot(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var appId = configuration["QQ:AppId"];
        var clientSecret = configuration["QQ:ClientSecret"];

        if (string.IsNullOrEmpty(appId) || string.IsNullOrEmpty(clientSecret))
        {
            throw new InvalidOperationException(
                "QQ Bot credentials not configured. Set QQ:AppId and QQ:ClientSecret in appsettings.json.");
        }

        var credential = new QqCredential
        {
            AppId = appId,
            ClientSecret = clientSecret,
            UserOpenId = "(config)"
        };

        return services.AddQqBot(credential);
    }
}
