using CoreWCF;
using Hospital.Api.Contracts;
using Hospital.Data;
using Hospital.Data.Entities;
using Hospital.Messaging;
using Hospital.Messaging.Events;
using Microsoft.EntityFrameworkCore;

namespace Hospital.Api.Services;

/// <summary>
/// SOAP service implementation. Each call gets its own instance (PerCall) and its own short-lived
/// DbContext from the factory. Write operations commit to PostgreSQL first and only then publish
/// a Redis event, so subscribers never hear about an appointment that was not saved.
/// </summary>
[ServiceBehavior(
    Name = "HospitalService",
    Namespace = ContractNamespaces.Service,
    InstanceContextMode = InstanceContextMode.PerCall,
    IncludeExceptionDetailInFaults = false)]
public class HospitalService(
    IDbContextFactory<HospitalDbContext> dbFactory,
    IAppointmentEventPublisher eventPublisher,
    ILogger<HospitalService> logger) : IHospitalService
{
    public const int DefaultNotificationCount = 20;
    public const int MaxNotificationCount = 100;

    // ------------------------------------------------------------------ Patients

    public Task<PatientDto> RegisterPatientAsync(PatientRequestDto patient) =>
        ExecuteAsync("RegisterPatient", async () =>
        {
            var input = RequestValidator.ValidatePatient(patient);
            await using var db = await dbFactory.CreateDbContextAsync();

            if (await db.Patients.AnyAsync(p => p.NationalId == input.NationalId))
                throw DuplicateNationalId();

            var entity = new Patient
            {
                FullName = input.FullName,
                NationalId = input.NationalId,
                Phone = input.Phone,
                Email = input.Email,
                CreatedAt = DateTime.UtcNow,
            };
            db.Patients.Add(entity);

            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (DbExceptionClassifier.IsUniqueViolation(ex))
            {
                throw DuplicateNationalId(); // lost a race with a concurrent registration
            }

            logger.LogInformation("Registered patient #{PatientId} (National ID {NationalId}).",
                entity.Id, MaskNationalId(entity.NationalId));
            return DtoMapper.ToDto(entity);
        });

    public Task<PatientDto> GetPatientByNationalIdAsync(string nationalId) =>
        ExecuteAsync("GetPatientByNationalId", async () =>
        {
            var id = RequestValidator.ValidateNationalId(nationalId);
            await using var db = await dbFactory.CreateDbContextAsync();
            var patient = await db.Patients.AsNoTracking().FirstOrDefaultAsync(p => p.NationalId == id)
                          ?? throw HospitalFaults.NotFound(ErrorCodes.PatientNotFound,
                              "No patient is registered with this National ID.");
            return DtoMapper.ToDto(patient);
        });

    // ------------------------------------------------------------------ Doctors & slots

    public Task<List<DoctorDto>> GetAllDoctorsAsync() =>
        ExecuteAsync("GetAllDoctors", async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var doctors = await db.Doctors.AsNoTracking()
                .OrderBy(d => d.Department).ThenBy(d => d.FullName)
                .ToListAsync();
            return doctors.Select(DtoMapper.ToDto).ToList();
        });

    public Task<List<DoctorAvailabilityDto>> GetAvailableSlotsAsync(int doctorId) =>
        ExecuteAsync("GetAvailableSlots", async () =>
        {
            RequestValidator.ValidateId(doctorId, "doctorId");
            await using var db = await dbFactory.CreateDbContextAsync();

            if (!await db.Doctors.AnyAsync(d => d.Id == doctorId))
                throw HospitalFaults.NotFound(ErrorCodes.DoctorNotFound, $"Doctor #{doctorId} does not exist.");

            var now = HospitalClock.Now;
            var today = DateOnly.FromDateTime(now);
            var currentTime = TimeOnly.FromDateTime(now);

            // Upcoming slots only, booked and free alike (IsBooked tells the client which is which).
            var slots = await db.DoctorAvailabilities.AsNoTracking()
                .Where(s => s.DoctorId == doctorId &&
                            (s.AvailableDate > today || (s.AvailableDate == today && s.StartTime > currentTime)))
                .OrderBy(s => s.AvailableDate).ThenBy(s => s.StartTime)
                .ToListAsync();
            return slots.Select(DtoMapper.ToDto).ToList();
        });

    // ------------------------------------------------------------------ Appointments

    public Task<AppointmentDto> BookAppointmentAsync(BookAppointmentRequestDto request) =>
        ExecuteAsync("BookAppointment", async () =>
        {
            var input = RequestValidator.ValidateBooking(request);
            await using var db = await dbFactory.CreateDbContextAsync();

            var patient = await db.Patients.FirstOrDefaultAsync(p => p.Id == input.PatientId)
                ?? throw HospitalFaults.NotFound(ErrorCodes.PatientNotFound, $"Patient #{input.PatientId} does not exist.");
            var doctor = await db.Doctors.FirstOrDefaultAsync(d => d.Id == input.DoctorId)
                ?? throw HospitalFaults.NotFound(ErrorCodes.DoctorNotFound, $"Doctor #{input.DoctorId} does not exist.");
            var slot = await db.DoctorAvailabilities.FirstOrDefaultAsync(s => s.Id == input.AvailabilityId)
                ?? throw HospitalFaults.NotFound(ErrorCodes.SlotNotFound, $"Time slot #{input.AvailabilityId} does not exist.");

            var when = $"{DtoMapper.FormatDate(slot.AvailableDate)} at {DtoMapper.FormatTime(slot.StartTime)}";

            if (slot.DoctorId != doctor.Id)
                throw HospitalFaults.Create(ErrorCodes.SlotDoctorMismatch,
                    $"Time slot #{slot.Id} does not belong to {doctor.DisplayName}.");
            if (slot.StartsAt <= HospitalClock.Now)
                throw HospitalFaults.Create(ErrorCodes.SlotInPast, $"The slot on {when} is in the past and cannot be booked.");
            if (slot.IsBooked)
                throw HospitalFaults.Conflict(ErrorCodes.SlotAlreadyBooked,
                    $"The slot on {when} with {doctor.DisplayName} is already booked. Please choose another time.");

            var patientBusy = await db.Appointments.AnyAsync(a =>
                a.PatientId == patient.Id && a.Status == AppointmentStatus.Confirmed &&
                a.Availability.AvailableDate == slot.AvailableDate && a.Availability.StartTime == slot.StartTime);
            if (patientBusy)
                throw HospitalFaults.Conflict(ErrorCodes.PatientTimeConflict,
                    $"{patient.FullName} already has a confirmed appointment on {when}.");

            slot.IsBooked = true;
            var appointment = new Appointment
            {
                Patient = patient,
                Doctor = doctor,
                Availability = slot,
                Status = AppointmentStatus.Confirmed,
                Notes = input.Notes,
                CreatedAt = DateTime.UtcNow,
            };
            db.Appointments.Add(appointment);

            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (DbExceptionClassifier.IsUniqueViolation(ex))
            {
                // Filtered unique index IX_Appointments_AvailabilityId_Confirmed caught a concurrent booking.
                throw HospitalFaults.Conflict(ErrorCodes.SlotAlreadyBooked,
                    $"The slot on {when} was just booked by another patient. Please choose another time.");
            }

            logger.LogInformation("Appointment #{AppointmentId} confirmed: patient #{PatientId} with doctor #{DoctorId} on {When}.",
                appointment.Id, patient.Id, doctor.Id, when);

            await eventPublisher.PublishAsync(AppointmentEvent.Create(
                AppointmentEventTypes.Confirmed, appointment.Id, patient.FullName,
                doctor.DisplayName, doctor.Department, slot.StartsAt));

            return DtoMapper.ToDto(appointment);
        });

    public Task<AppointmentDto> CancelAppointmentAsync(int appointmentId) =>
        ExecuteAsync("CancelAppointment", async () =>
        {
            RequestValidator.ValidateId(appointmentId, "appointmentId");
            await using var db = await dbFactory.CreateDbContextAsync();

            var appointment = await db.Appointments
                .Include(a => a.Patient)
                .Include(a => a.Doctor)
                .Include(a => a.Availability)
                .FirstOrDefaultAsync(a => a.Id == appointmentId)
                ?? throw HospitalFaults.NotFound(ErrorCodes.AppointmentNotFound, $"Appointment #{appointmentId} does not exist.");

            if (appointment.Status == AppointmentStatus.Cancelled)
                throw HospitalFaults.Conflict(ErrorCodes.AppointmentAlreadyCancelled,
                    $"Appointment #{appointmentId} is already cancelled.");

            appointment.Status = AppointmentStatus.Cancelled;
            appointment.Availability.IsBooked = false; // the slot becomes bookable again
            await db.SaveChangesAsync();

            logger.LogInformation("Appointment #{AppointmentId} cancelled; slot #{SlotId} released.",
                appointment.Id, appointment.AvailabilityId);

            await eventPublisher.PublishAsync(AppointmentEvent.Create(
                AppointmentEventTypes.Cancelled, appointment.Id, appointment.Patient.FullName,
                appointment.Doctor.DisplayName, appointment.Doctor.Department, appointment.Availability.StartsAt));

            return DtoMapper.ToDto(appointment);
        });

    public Task<List<AppointmentDto>> GetPatientAppointmentsAsync(string nationalId) =>
        ExecuteAsync("GetPatientAppointments", async () =>
        {
            var id = RequestValidator.ValidateNationalId(nationalId);
            await using var db = await dbFactory.CreateDbContextAsync();

            var patient = await db.Patients.AsNoTracking().FirstOrDefaultAsync(p => p.NationalId == id)
                ?? throw HospitalFaults.NotFound(ErrorCodes.PatientNotFound, "No patient is registered with this National ID.");

            var appointments = await db.Appointments.AsNoTracking()
                .Include(a => a.Patient)
                .Include(a => a.Doctor)
                .Include(a => a.Availability)
                .Where(a => a.PatientId == patient.Id)
                .OrderBy(a => a.Availability.AvailableDate).ThenBy(a => a.Availability.StartTime)
                .ToListAsync();
            return appointments.Select(DtoMapper.ToDto).ToList();
        });

    // ------------------------------------------------------------------ Notifications (Redis → DB)

    public Task<List<NotificationDto>> GetRecentNotificationsAsync(int count) =>
        ExecuteAsync("GetRecentNotifications", async () =>
        {
            var take = count <= 0 ? DefaultNotificationCount : Math.Min(count, MaxNotificationCount);
            await using var db = await dbFactory.CreateDbContextAsync();
            var logs = await db.NotificationLogs.AsNoTracking()
                .OrderByDescending(n => n.ReceivedAt).ThenByDescending(n => n.Id)
                .Take(take)
                .ToListAsync();
            return logs.Select(DtoMapper.ToDto).ToList();
        });

    // ------------------------------------------------------------------ Helpers

    /// <summary>
    /// Single error-handling boundary for every operation: business faults pass through (tagged with
    /// the operation name), anything unexpected is logged and replaced by a generic INTERNAL_ERROR fault.
    /// </summary>
    private async Task<T> ExecuteAsync<T>(string operation, Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (FaultException<HospitalFault> fault)
        {
            fault.Detail.Operation = operation;
            logger.LogWarning("SOAP {Operation} rejected [{ErrorCode}]: {Message}",
                operation, fault.Detail.ErrorCode, fault.Detail.Message);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "SOAP {Operation} failed unexpectedly.", operation);
            throw HospitalFaults.Internal(operation);
        }
    }

    private static FaultException<HospitalFault> DuplicateNationalId() =>
        HospitalFaults.Conflict(ErrorCodes.DuplicateNationalId,
            "A patient with this National ID is already registered.");

    /// <summary>National IDs are personal data (KVKK/GDPR): only the last 4 digits go to the logs.</summary>
    private static string MaskNationalId(string nationalId) =>
        nationalId.Length <= 4 ? nationalId : new string('*', nationalId.Length - 4) + nationalId[^4..];
}
