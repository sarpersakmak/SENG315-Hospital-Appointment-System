using Hospital.Messaging.Events;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Hospital.Messaging;

/// <summary>Publishes appointment events to Redis Pub/Sub (PUBLISH appointments:confirmed|cancelled).</summary>
public sealed class RedisAppointmentPublisher(
    IConnectionMultiplexer redis,
    ILogger<RedisAppointmentPublisher> logger) : IAppointmentEventPublisher
{
    public async Task<bool> PublishAsync(AppointmentEvent appointmentEvent)
    {
        var channel = RedisChannels.ForEventType(appointmentEvent.EventType);
        var payload = AppointmentEventSerializer.Serialize(appointmentEvent);

        try
        {
            var subscriber = redis.GetSubscriber();
            var receivers = await subscriber.PublishAsync(RedisChannel.Literal(channel), payload);

            logger.LogInformation(
                "[Redis PUB] {EventType} #{AppointmentId} -> '{Channel}' delivered to {Receivers} subscriber(s). EventId={EventId}",
                appointmentEvent.EventType, appointmentEvent.AppointmentId, channel, receivers, appointmentEvent.EventId);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "[Redis PUB] Failed to publish {EventType} #{AppointmentId} to '{Channel}'. The appointment itself was saved.",
                appointmentEvent.EventType, appointmentEvent.AppointmentId, channel);
            return false;
        }
    }
}
