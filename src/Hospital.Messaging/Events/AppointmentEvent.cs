namespace Hospital.Messaging.Events;

/// <summary>JSON payload broadcast on the <c>appointments:*</c> Redis channels.</summary>
public sealed class AppointmentEvent
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public string EventType { get; init; } = string.Empty;
    public int AppointmentId { get; init; }
    public string PatientName { get; init; } = string.Empty;
    public string DoctorName { get; init; } = string.Empty;
    public string Department { get; init; } = string.Empty;

    /// <summary>Slot start in hospital local time (Europe/Istanbul).</summary>
    public DateTime AppointmentTime { get; init; }

    /// <summary>When the event was raised (UTC).</summary>
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;

    public static AppointmentEvent Create(
        string eventType, int appointmentId, string patientName, string doctorName,
        string department, DateTime appointmentTime) => new()
    {
        EventId = Guid.NewGuid(),
        EventType = eventType,
        AppointmentId = appointmentId,
        PatientName = patientName,
        DoctorName = doctorName,
        Department = department,
        AppointmentTime = DateTime.SpecifyKind(appointmentTime, DateTimeKind.Unspecified),
        Timestamp = DateTime.UtcNow,
    };
}

public static class AppointmentEventTypes
{
    public const string Confirmed = "AppointmentConfirmed";
    public const string Cancelled = "AppointmentCancelled";
}
