namespace Hospital.Data.Entities;

/// <summary>
/// A bookable time slot in a doctor's calendar. A slot can have many appointments over its
/// lifetime (booked → cancelled → booked again), but at most one <c>Confirmed</c> appointment,
/// which a filtered unique index enforces at database level.
/// </summary>
public class DoctorAvailability
{
    public int Id { get; set; }
    public int DoctorId { get; set; }
    public DateOnly AvailableDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public bool IsBooked { get; set; }

    public Doctor Doctor { get; set; } = null!;
    public ICollection<Appointment> Appointments { get; set; } = new List<Appointment>();

    /// <summary>Slot start as a local (hospital time) date-time.</summary>
    public DateTime StartsAt => AvailableDate.ToDateTime(StartTime);
}
