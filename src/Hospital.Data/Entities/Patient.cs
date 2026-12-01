namespace Hospital.Data.Entities;

/// <summary>A registered patient. <see cref="NationalId"/> is the 11-digit Turkish ID number and is unique.</summary>
public class Patient
{
    public int Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string NationalId { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<Appointment> Appointments { get; set; } = new List<Appointment>();
}
