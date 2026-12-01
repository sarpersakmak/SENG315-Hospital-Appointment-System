using Hospital.Api.Contracts;
using Hospital.Api.Services;
using Hospital.Data;
using Hospital.Data.Seeding;
using Hospital.Messaging;
using Hospital.Messaging.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Hospital.Tests.TestSupport;

/// <summary>
/// A <see cref="HospitalService"/> wired to a seeded InMemory database and a mocked Redis publisher,
/// so API-layer rules can be tested without PostgreSQL or Redis.
/// </summary>
public sealed class ServiceTestContext
{
    public InMemoryDbContextFactory DbFactory { get; } = new();
    public Mock<IAppointmentEventPublisher> Publisher { get; } = new();
    public List<AppointmentEvent> PublishedEvents { get; } = [];
    public HospitalService Service { get; }

    private ServiceTestContext()
    {
        Publisher
            .Setup(p => p.PublishAsync(It.IsAny<AppointmentEvent>()))
            .Callback<AppointmentEvent>(PublishedEvents.Add)
            .ReturnsAsync(true);
        Service = new HospitalService(DbFactory, Publisher.Object, NullLogger<HospitalService>.Instance);
    }

    public static async Task<ServiceTestContext> CreateAsync()
    {
        var context = new ServiceTestContext();
        await using var db = context.DbFactory.CreateDbContext();
        await DbSeeder.SeedAsync(db, HospitalClock.Today);
        return context;
    }

    public HospitalDbContext NewDb() => DbFactory.CreateDbContext();

    public static PatientRequestDto ValidPatient(string nationalId = "12345678901") => new()
    {
        FullName = "Deniz Şahin",
        NationalId = nationalId,
        Phone = "+90 532 111 22 33",
        Email = "Deniz.Sahin@Example.com",
    };

    public async Task<PatientDto> RegisterAsync(string nationalId = "12345678901") =>
        await Service.RegisterPatientAsync(ValidPatient(nationalId));

    /// <summary>First free upcoming slot of the given doctor (or of doctor #1).</summary>
    public async Task<(int DoctorId, int SlotId)> FirstFreeSlotAsync(int? doctorId = null)
    {
        await using var db = NewDb();
        var slot = await db.DoctorAvailabilities
            .Where(s => !s.IsBooked && (doctorId == null || s.DoctorId == doctorId))
            .OrderBy(s => s.DoctorId).ThenBy(s => s.AvailableDate).ThenBy(s => s.StartTime)
            .FirstAsync();
        return (slot.DoctorId, slot.Id);
    }

    public async Task<AppointmentDto> BookAsync(int patientId, int doctorId, int slotId, string? notes = null) =>
        await Service.BookAppointmentAsync(new BookAppointmentRequestDto
        {
            PatientId = patientId,
            DoctorId = doctorId,
            AvailabilityId = slotId,
            Notes = notes,
        });
}
