using System.Globalization;
using Hospital.Api.Contracts;
using Hospital.Data.Entities;

namespace Hospital.Api.Services;

/// <summary>Entity → SOAP data contract mapping. Entities never cross the service boundary.</summary>
public static class DtoMapper
{
    private const string DateFormat = "yyyy-MM-dd";
    private const string TimeFormat = "HH:mm";

    public static PatientDto ToDto(Patient p) => new()
    {
        Id = p.Id,
        FullName = p.FullName,
        NationalId = p.NationalId,
        Phone = p.Phone,
        Email = p.Email,
        CreatedAt = AsUtc(p.CreatedAt),
    };

    public static DoctorDto ToDto(Doctor d) => new()
    {
        Id = d.Id,
        FullName = d.FullName,
        Department = d.Department,
        Title = d.Title,
    };

    public static DoctorAvailabilityDto ToDto(DoctorAvailability s) => new()
    {
        Id = s.Id,
        DoctorId = s.DoctorId,
        AvailableDate = FormatDate(s.AvailableDate),
        StartTime = FormatTime(s.StartTime),
        EndTime = FormatTime(s.EndTime),
        IsBooked = s.IsBooked,
    };

    /// <summary>Requires Patient, Doctor and Availability to be loaded.</summary>
    public static AppointmentDto ToDto(Appointment a) => new()
    {
        Id = a.Id,
        PatientId = a.PatientId,
        PatientName = a.Patient.FullName,
        DoctorId = a.DoctorId,
        DoctorName = a.Doctor.DisplayName,
        Department = a.Doctor.Department,
        AvailabilityId = a.AvailabilityId,
        AppointmentDate = FormatDate(a.Availability.AvailableDate),
        StartTime = FormatTime(a.Availability.StartTime),
        EndTime = FormatTime(a.Availability.EndTime),
        Status = a.Status,
        Notes = a.Notes,
        CreatedAt = AsUtc(a.CreatedAt),
    };

    public static NotificationDto ToDto(NotificationLog n) => new()
    {
        Id = n.Id,
        Channel = n.Channel,
        EventType = n.EventType,
        MessagePayload = n.MessagePayload,
        ReceivedAt = AsUtc(n.ReceivedAt),
    };

    public static string FormatDate(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);
    public static string FormatTime(TimeOnly time) => time.ToString(TimeFormat, CultureInfo.InvariantCulture);

    private static DateTime AsUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
