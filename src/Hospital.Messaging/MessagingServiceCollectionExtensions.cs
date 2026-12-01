using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Hospital.Messaging;

public static class MessagingServiceCollectionExtensions
{
    /// <summary>
    /// Registers the shared Redis connection, the event publisher and the background subscriber.
    /// <paramref name="redisConnection"/> is REDIS_URL (e.g. Upstash <c>rediss://default:***@host:6379</c>)
    /// or a native StackExchange.Redis configuration string.
    /// </summary>
    public static IServiceCollection AddHospitalMessaging(this IServiceCollection services, string? redisConnection)
    {
        var options = RedisConnectionFactory.CreateOptions(redisConnection);

        // One multiplexer per process, as StackExchange.Redis recommends. Created on first use.
        services.AddSingleton<IConnectionMultiplexer>(sp =>
        {
            var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Hospital.Messaging.Redis");
            logger.LogInformation("Connecting to Redis at {Endpoints} (TLS: {Tls})...",
                string.Join(", ", options.EndPoints), options.Ssl);
            var multiplexer = ConnectionMultiplexer.Connect(options);
            multiplexer.ConnectionFailed += (_, e) =>
                logger.LogWarning("Redis connection lost ({FailureType}) on {Endpoint}.", e.FailureType, e.EndPoint);
            multiplexer.ConnectionRestored += (_, e) =>
                logger.LogInformation("Redis connection restored on {Endpoint}.", e.EndPoint);
            return multiplexer;
        });

        services.AddSingleton<IAppointmentEventPublisher, RedisAppointmentPublisher>();
        services.AddHostedService<RedisNotificationWorker>();
        return services;
    }
}
