using Hospital.Data;
using Hospital.Data.Entities;
using Hospital.Data.Seeding;
using Hospital.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Hospital.Tests.Data;

public class DataLayerTests
{
    [Fact]
    public async Task Patient_IsPersisted_AndQueryableByNationalId()
    {
        var factory = new InMemoryDbContextFactory();
        await using (var db = factory.CreateDbContext())
        {
            db.Patients.Add(new Patient
            {
                FullName = "Ali Veli", NationalId = "10000000146", Phone = "05321112233", Email = "ali@example.com",
            });
            await db.SaveChangesAsync();
        }

        // A new context proves the row came from the store, not the change tracker.
        await using var verify = factory.CreateDbContext();
        var patient = await verify.Patients.SingleAsync(p => p.NationalId == "10000000146");
        Assert.True(patient.Id > 0);
        Assert.Equal("Ali Veli", patient.FullName);
    }

    [Fact]
    public async Task Appointment_LoadsPatientDoctorAndSlotNavigations()
    {
        var factory = new InMemoryDbContextFactory();
        await using (var db = factory.CreateDbContext())
        {
            await DbSeeder.SeedAsync(db, HospitalClock.Today);
            var slot = await db.DoctorAvailabilities.Include(s => s.Doctor).FirstAsync();
            var patient = new Patient { FullName = "Ece Ak", NationalId = "20000000000", Phone = "05320000000", Email = "e@x.io" };
            db.Appointments.Add(new Appointment
            {
                Patient = patient, Doctor = slot.Doctor, Availability = slot, Status = AppointmentStatus.Confirmed,
            });
            await db.SaveChangesAsync();
        }

        await using var verify = factory.CreateDbContext();
        var appointment = await verify.Appointments
            .Include(a => a.Patient).Include(a => a.Doctor).Include(a => a.Availability)
            .SingleAsync();
        Assert.Equal("Ece Ak", appointment.Patient.FullName);
        Assert.Equal(appointment.DoctorId, appointment.Availability.DoctorId);
        Assert.Equal(AppointmentStatus.Confirmed, appointment.Status);
    }

    [Fact]
    public void Model_DeclaresUniqueNationalIdIndex()
    {
        using var db = new InMemoryDbContextFactory().CreateDbContext();
        var index = db.Model.FindEntityType(typeof(Patient))!.GetIndexes()
            .Single(i => i.Properties.Single().Name == nameof(Patient.NationalId));
        Assert.True(index.IsUnique);
    }

    [Fact]
    public void Model_DeclaresFilteredUniqueIndex_OneConfirmedAppointmentPerSlot()
    {
        using var db = new InMemoryDbContextFactory().CreateDbContext();
        var index = db.Model.FindEntityType(typeof(Appointment))!.GetIndexes()
            .Single(i => i.GetDatabaseName() == "IX_Appointments_AvailabilityId_Confirmed");
        Assert.True(index.IsUnique);
        Assert.Equal("\"Status\" = 'Confirmed'", index.GetFilter());
    }

    [Fact]
    public void Model_RestrictsDeletesOnAppointmentForeignKeys()
    {
        using var db = new InMemoryDbContextFactory().CreateDbContext();
        var foreignKeys = db.Model.FindEntityType(typeof(Appointment))!.GetForeignKeys().ToList();
        Assert.Equal(3, foreignKeys.Count);
        Assert.All(foreignKeys, fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
    }

    [Fact]
    public async Task Seeder_CreatesFourDepartments_WithUpcomingWeekdaySlots()
    {
        var today = new DateOnly(2026, 11, 26); // Thursday
        await using var db = new InMemoryDbContextFactory().CreateDbContext();

        var result = await DbSeeder.SeedAsync(db, today);

        var departments = await db.Doctors.Select(d => d.Department).Distinct().ToListAsync();
        Assert.Superset(new HashSet<string> { "Cardiology", "Neurology", "Orthopedics", "Dermatology" }, departments.ToHashSet());
        Assert.True(await db.Doctors.CountAsync() >= 4);

        var expectedSlots = DbSeeder.Doctors.Count * DbSeeder.DefaultBusinessDays * DbSeeder.SlotStartTimes.Count;
        Assert.Equal(expectedSlots, result.SlotsAdded);

        var slots = await db.DoctorAvailabilities.ToListAsync();
        Assert.All(slots, s =>
        {
            Assert.True(s.AvailableDate > today);
            Assert.DoesNotContain(s.AvailableDate.DayOfWeek, new[] { DayOfWeek.Saturday, DayOfWeek.Sunday });
            Assert.True(s.EndTime > s.StartTime);
            Assert.False(s.IsBooked);
        });
    }

    [Fact]
    public async Task Seeder_IsIdempotent_AndTopsUpNewDays()
    {
        var factory = new InMemoryDbContextFactory();
        await using var db = factory.CreateDbContext();
        var monday = new DateOnly(2026, 11, 23);

        await DbSeeder.SeedAsync(db, monday);
        var again = await DbSeeder.SeedAsync(db, monday);
        Assert.Equal(new SeedResult(0, 0), again);

        // One day later the rolling window gains exactly one new business day per doctor.
        var nextDay = await DbSeeder.SeedAsync(db, monday.AddDays(1));
        Assert.Equal(0, nextDay.DoctorsAdded);
        Assert.Equal(DbSeeder.Doctors.Count * DbSeeder.SlotStartTimes.Count, nextDay.SlotsAdded);
    }

    [Fact]
    public void NextBusinessDays_SkipsWeekends()
    {
        var friday = new DateOnly(2026, 11, 27);
        var days = DbSeeder.NextBusinessDays(friday, 3);
        Assert.Equal(new[] { new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2) }, days);
    }
}

public class DatabaseConnectionResolverTests
{
    [Fact]
    public void Normalize_ConvertsNeonStyleUrl_ToNpgsqlConnectionString()
    {
        var result = DatabaseConnectionResolver.Normalize(
            "postgresql://neondb_owner:p%40ss@ep-cool-sky-123.eu-central-1.aws.neon.tech/neondb?sslmode=require&channel_binding=require");

        var builder = new NpgsqlConnectionStringBuilder(result);
        Assert.Equal("ep-cool-sky-123.eu-central-1.aws.neon.tech", builder.Host);
        Assert.Equal(5432, builder.Port);
        Assert.Equal("neondb", builder.Database);
        Assert.Equal("neondb_owner", builder.Username);
        Assert.Equal("p@ss", builder.Password);
        Assert.Equal(SslMode.Require, builder.SslMode);
    }

    [Fact]
    public void Normalize_KeepsExplicitPort_AndPassesThroughKeyValueStrings()
    {
        var fromUrl = new NpgsqlConnectionStringBuilder(
            DatabaseConnectionResolver.Normalize("postgres://u:p@localhost:5433/hospitaldb"));
        Assert.Equal(5433, fromUrl.Port);

        const string keyValue = "Host=localhost;Port=5433;Database=hospitaldb;Username=hospital;Password=x";
        Assert.Equal(keyValue, DatabaseConnectionResolver.Normalize(keyValue));
    }

    [Fact]
    public void Resolve_PrefersDatabaseUrl_AndReturnsNullWhenNothingConfigured()
    {
        Assert.Contains("Host=db.example.com",
            DatabaseConnectionResolver.Resolve("postgresql://u:p@db.example.com/app", "Host=other"));
        Assert.Equal("Host=other", DatabaseConnectionResolver.Resolve("  ", "Host=other"));
        Assert.Null(DatabaseConnectionResolver.Resolve(null, ""));
    }
}
