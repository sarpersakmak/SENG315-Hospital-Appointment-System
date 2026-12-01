namespace Hospital.Data.Entities;

public class Appointment
{
    public int Id { get; set; }
    public int PatientId { get; set; }
    public int DoctorId { get; set; }
    public int AvailabilityId { get; set; }

    /// <summary>One of <see cref="AppointmentStatus"/>.</summary>
    public string Status { get; set; } = AppointmentStatus.Confirmed;

    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Patient Patient { get; set; } = null!;
    public Doctor Doctor { get; set; } = null!;
    public DoctorAvailability Availability { get; set; } = null!;
}

public static class AppointmentStatus
{
    public const string Confirmed = "Confirmed";
    public const string Cancelled = "Cancelled";
}
