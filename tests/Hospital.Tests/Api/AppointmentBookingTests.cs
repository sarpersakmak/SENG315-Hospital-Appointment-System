using Hospital.Api.Contracts;
using Hospital.Api.Services;
using Hospital.Data;
using Hospital.Data.Entities;
using Hospital.Messaging;
using Hospital.Messaging.Events;
using Hospital.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Hospital.Tests.Api;

public class AppointmentBookingTests
{
    [Fact]
    public async Task GetAllDoctors_ReturnsSeededDoctors()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var doctors = await ctx.Service.GetAllDoctorsAsync();
        Assert.True(doctors.Count >= 4);
        Assert.Contains(doctors, d => d.Department == "Cardiology");
    }

    [Fact]
    public async Task GetAvailableSlots_ReturnsOrderedUpcomingSlots_AndValidatesDoctor()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var slots = await ctx.Service.GetAvailableSlotsAsync(1);

        Assert.NotEmpty(slots);
        Assert.All(slots, s => Assert.Equal(1, s.DoctorId));
        var keys = slots.Select(s => s.AvailableDate + s.StartTime).ToList();
        Assert.Equal(keys.OrderBy(k => k, StringComparer.Ordinal), keys);

        await FaultAssert.ThrowsAsync(ErrorCodes.DoctorNotFound, () => ctx.Service.GetAvailableSlotsAsync(999));
        await FaultAssert.ThrowsAsync(ErrorCodes.ValidationError, () => ctx.Service.GetAvailableSlotsAsync(0));
    }

    [Fact]
    public async Task BookAppointment_ConfirmsBooksSlotAndPublishesConfirmedEvent()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var patient = await ctx.RegisterAsync();
        var (doctorId, slotId) = await ctx.FirstFreeSlotAsync();

        var appointment = await ctx.BookAsync(patient.Id, doctorId, slotId, "  First visit  ");

        Assert.Equal("Confirmed", appointment.Status);
        Assert.Equal("First visit", appointment.Notes);
        Assert.Equal(slotId, appointment.AvailabilityId);

        await using var db = ctx.NewDb();
        Assert.True((await db.DoctorAvailabilities.FindAsync(slotId))!.IsBooked);
        Assert.Equal(AppointmentStatus.Confirmed, (await db.Appointments.FindAsync(appointment.Id))!.Status);

        var evt = Assert.Single(ctx.PublishedEvents);
        Assert.Equal(AppointmentEventTypes.Confirmed, evt.EventType);
        Assert.Equal(appointment.Id, evt.AppointmentId);
        Assert.Equal("Deniz Şahin", evt.PatientName);
        Assert.Equal(appointment.Department, evt.Department);
    }

    [Fact]
    public async Task BookAppointment_PreventsDoubleBooking()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var first = await ctx.RegisterAsync("11111111111");
        var second = await ctx.RegisterAsync("22222222222");
        var (doctorId, slotId) = await ctx.FirstFreeSlotAsync();
        await ctx.BookAsync(first.Id, doctorId, slotId);

        var fault = await FaultAssert.ThrowsAsync(ErrorCodes.SlotAlreadyBooked,
            () => ctx.BookAsync(second.Id, doctorId, slotId));

        Assert.Contains("already booked", fault.Detail.Message);
        Assert.Equal("BookAppointment", fault.Detail.Operation);
        await using var db = ctx.NewDb();
        Assert.Equal(1, await db.Appointments.CountAsync(a => a.AvailabilityId == slotId));
        ctx.Publisher.Verify(p => p.PublishAsync(It.IsAny<AppointmentEvent>()), Times.Once);
    }

    [Theory]
    [InlineData(999, 1, 1, ErrorCodes.PatientNotFound)]
    [InlineData(1, 999, 1, ErrorCodes.DoctorNotFound)]
    [InlineData(1, 1, 99999, ErrorCodes.SlotNotFound)]
    public async Task BookAppointment_RejectsUnknownReferences(int patientId, int doctorId, int slotId, string code)
    {
        var ctx = await ServiceTestContext.CreateAsync();
        await ctx.RegisterAsync(); // patient #1
        await FaultAssert.ThrowsAsync(code, () => ctx.BookAsync(patientId, doctorId, slotId));
        Assert.Empty(ctx.PublishedEvents);
    }

    [Fact]
    public async Task BookAppointment_RejectsSlotOfAnotherDoctor()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var patient = await ctx.RegisterAsync();
        var (_, slotOfDoctor2) = await ctx.FirstFreeSlotAsync(doctorId: 2);

        await FaultAssert.ThrowsAsync(ErrorCodes.SlotDoctorMismatch, () => ctx.BookAsync(patient.Id, 1, slotOfDoctor2));
    }

    [Fact]
    public async Task BookAppointment_RejectsPastSlot()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var patient = await ctx.RegisterAsync();
        int pastSlotId;
        await using (var db = ctx.NewDb())
        {
            var slot = new DoctorAvailability
            {
                DoctorId = 1, AvailableDate = HospitalClock.Today.AddDays(-1),
                StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(9, 30),
            };
            db.DoctorAvailabilities.Add(slot);
            await db.SaveChangesAsync();
            pastSlotId = slot.Id;
        }

        await FaultAssert.ThrowsAsync(ErrorCodes.SlotInPast, () => ctx.BookAsync(patient.Id, 1, pastSlotId));
    }

    [Fact]
    public async Task BookAppointment_RejectsPatientWithAnotherAppointmentAtSameTime()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var patient = await ctx.RegisterAsync();
        var (_, slotDoctor1) = await ctx.FirstFreeSlotAsync(doctorId: 1);
        var (_, slotDoctor2) = await ctx.FirstFreeSlotAsync(doctorId: 2); // same date & time, other doctor

        await ctx.BookAsync(patient.Id, 1, slotDoctor1);
        await FaultAssert.ThrowsAsync(ErrorCodes.PatientTimeConflict, () => ctx.BookAsync(patient.Id, 2, slotDoctor2));
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, -1, 1)]
    [InlineData(1, 1, 0)]
    public async Task BookAppointment_RejectsNonPositiveIds(int patientId, int doctorId, int slotId)
    {
        var ctx = await ServiceTestContext.CreateAsync();
        await FaultAssert.ThrowsAsync(ErrorCodes.ValidationError, () => ctx.BookAsync(patientId, doctorId, slotId));
    }

    [Fact]
    public async Task BookAppointment_RejectsTooLongNotes_AndNullRequest()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var patient = await ctx.RegisterAsync();
        var (doctorId, slotId) = await ctx.FirstFreeSlotAsync();

        await FaultAssert.ThrowsAsync(ErrorCodes.ValidationError,
            () => ctx.BookAsync(patient.Id, doctorId, slotId, new string('x', RequestValidator.MaxNotesLength + 1)));
        await FaultAssert.ThrowsAsync(ErrorCodes.ValidationError, () => ctx.Service.BookAppointmentAsync(null!));
    }

    [Fact]
    public async Task BookAppointment_StillSucceeds_WhenEventPublishingFails()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        ctx.Publisher.Setup(p => p.PublishAsync(It.IsAny<AppointmentEvent>())).ReturnsAsync(false);
        var patient = await ctx.RegisterAsync();
        var (doctorId, slotId) = await ctx.FirstFreeSlotAsync();

        var appointment = await ctx.BookAsync(patient.Id, doctorId, slotId);

        Assert.Equal("Confirmed", appointment.Status);
    }

    [Fact]
    public async Task UnexpectedErrors_BecomeGenericInternalFault_WithoutInternalDetails()
    {
        var service = new HospitalService(new ThrowingDbContextFactory(), Mock.Of<IAppointmentEventPublisher>(),
            NullLogger<HospitalService>.Instance);

        var fault = await FaultAssert.ThrowsAsync(ErrorCodes.InternalError, () => service.GetAllDoctorsAsync());

        Assert.DoesNotContain("hunter2", fault.Detail.Message);
        Assert.DoesNotContain("hunter2", fault.Reason.ToString());
    }

    /// <summary>Simulates an infrastructure failure (e.g. the database is unreachable).</summary>
    private sealed class ThrowingDbContextFactory : IDbContextFactory<HospitalDbContext>
    {
        public HospitalDbContext CreateDbContext() =>
            throw new InvalidOperationException("connection string secret=hunter2");
    }
}
