using Hospital.Messaging.Events;
using StackExchange.Redis;

namespace Hospital.Messaging;

public static class RedisChannels
{
    public const string Confirmed = "appointments:confirmed";
    public const string Cancelled = "appointments:cancelled";
    public const string AllAppointmentsPattern = "appointments:*";

    public static RedisChannel ConfirmedChannel { get; } = RedisChannel.Literal(Confirmed);
    public static RedisChannel CancelledChannel { get; } = RedisChannel.Literal(Cancelled);
    public static RedisChannel AllAppointments { get; } = RedisChannel.Pattern(AllAppointmentsPattern);

    /// <summary>Routes an event to its channel by <see cref="AppointmentEvent.EventType"/>.</summary>
    public static string ForEventType(string eventType) => eventType switch
    {
        AppointmentEventTypes.Confirmed => Confirmed,
        AppointmentEventTypes.Cancelled => Cancelled,
        _ => throw new ArgumentOutOfRangeException(nameof(eventType), eventType, "Unknown appointment event type."),
    };
}
