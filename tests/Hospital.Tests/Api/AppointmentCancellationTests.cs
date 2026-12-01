using Hospital.Api.Contracts;
using Hospital.Data.Entities;
using Hospital.Messaging.Events;
using Hospital.Tests.TestSupport;

namespace Hospital.Tests.Api;

public class AppointmentCancellationTests
{
    [Fact]
    public async Task CancelAppointment_CancelsReleasesSlotAndPublishesCancelledEvent()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var patient = await ctx.RegisterAsync();
        var (doctorId, slotId) = await ctx.FirstFreeSlotAsync();
        var booked = await ctx.BookAsync(patient.Id, doctorId, slotId);

        var cancelled = await ctx.Service.CancelAppointmentAsync(booked.Id);

        Assert.Equal("Cancelled", cancelled.Status);
        await using var db = ctx.NewDb();
        Assert.Equal(AppointmentStatus.Cancelled, (await db.Appointments.FindAsync(booked.Id))!.Status);
        Assert.False((await db.DoctorAvailabilities.FindAsync(slotId))!.IsBooked);

        Assert.Collection(ctx.PublishedEvents,
            e => Assert.Equal(AppointmentEventTypes.Confirmed, e.EventType),
            e =>
            {
                Assert.Equal(AppointmentEventTypes.Cancelled, e.EventType);
                Assert.Equal(booked.Id, e.AppointmentId);
            });
    }

    [Fact]
    public async Task CancelledSlot_CanBeBookedAgain()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var first = await ctx.RegisterAsync("11111111111");
        var second = await ctx.RegisterAsync("22222222222");
        var (doctorId, slotId) = await ctx.FirstFreeSlotAsync();

        var original = await ctx.BookAsync(first.Id, doctorId, slotId);
        await ctx.Service.CancelAppointmentAsync(original.Id);
        var rebooked = await ctx.BookAsync(second.Id, doctorId, slotId);

        Assert.Equal("Confirmed", rebooked.Status);
        Assert.NotEqual(original.Id, rebooked.Id);
    }

    [Fact]
    public async Task CancelAppointment_RejectsAlreadyCancelled()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var patient = await ctx.RegisterAsync();
        var (doctorId, slotId) = await ctx.FirstFreeSlotAsync();
        var booked = await ctx.BookAsync(patient.Id, doctorId, slotId);
        await ctx.Service.CancelAppointmentAsync(booked.Id);

        await FaultAssert.ThrowsAsync(ErrorCodes.AppointmentAlreadyCancelled,
            () => ctx.Service.CancelAppointmentAsync(booked.Id));
        Assert.Equal(2, ctx.PublishedEvents.Count); // no second "cancelled" event
    }

    [Fact]
    public async Task CancelAppointment_RejectsUnknownAndInvalidIds()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        await FaultAssert.ThrowsAsync(ErrorCodes.AppointmentNotFound, () => ctx.Service.CancelAppointmentAsync(12345));
        await FaultAssert.ThrowsAsync(ErrorCodes.ValidationError, () => ctx.Service.CancelAppointmentAsync(0));
    }

    [Fact]
    public async Task GetPatientAppointments_ListsBookingsWithStatus()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        var patient = await ctx.RegisterAsync("33333333333");
        var slots = await ctx.Service.GetAvailableSlotsAsync(1);
        var a1 = await ctx.BookAsync(patient.Id, 1, slots[0].Id);
        await ctx.BookAsync(patient.Id, 1, slots[1].Id);
        await ctx.Service.CancelAppointmentAsync(a1.Id);

        var list = await ctx.Service.GetPatientAppointmentsAsync("33333333333");

        Assert.Equal(2, list.Count);
        Assert.Equal(new[] { "Cancelled", "Confirmed" }, list.Select(a => a.Status));
        Assert.All(list, a => Assert.False(string.IsNullOrEmpty(a.DoctorName)));
    }

    [Fact]
    public async Task GetPatientAppointments_FaultsForUnknownOrInvalidNationalId()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        await FaultAssert.ThrowsAsync(ErrorCodes.PatientNotFound, () => ctx.Service.GetPatientAppointmentsAsync("44444444444"));
        await FaultAssert.ThrowsAsync(ErrorCodes.ValidationError, () => ctx.Service.GetPatientAppointmentsAsync("4444"));
    }

    [Fact]
    public async Task GetRecentNotifications_ReturnsNewestFirst_AndClampsCount()
    {
        var ctx = await ServiceTestContext.CreateAsync();
        await using (var db = ctx.NewDb())
        {
            var start = DateTime.UtcNow.AddMinutes(-200);
            for (var i = 0; i < 120; i++)
                db.NotificationLogs.Add(new NotificationLog
                {
                    Channel = "appointments:confirmed", EventType = "AppointmentConfirmed",
                    MessagePayload = $"{{\"n\":{i}}}", ReceivedAt = start.AddMinutes(i),
                });
            await db.SaveChangesAsync();
        }

        var latest = await ctx.Service.GetRecentNotificationsAsync(3);
        Assert.Equal(3, latest.Count);
        Assert.Equal("{\"n\":119}", latest[0].MessagePayload);
        Assert.True(latest[0].ReceivedAt > latest[1].ReceivedAt);

        Assert.Equal(20, (await ctx.Service.GetRecentNotificationsAsync(0)).Count);   // default
        Assert.Equal(100, (await ctx.Service.GetRecentNotificationsAsync(500)).Count); // upper bound
    }
}
