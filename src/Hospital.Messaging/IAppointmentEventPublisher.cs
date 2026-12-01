using Hospital.Messaging.Events;

namespace Hospital.Messaging;

public interface IAppointmentEventPublisher
{
    /// <summary>
    /// Publishes the event to the channel matching its type. Returns <c>false</c> instead of throwing
    /// when the broker is unreachable: the appointment is already committed, and a missed
    /// notification must not roll back or fail the booking.
    /// </summary>
    Task<bool> PublishAsync(AppointmentEvent appointmentEvent);
}
