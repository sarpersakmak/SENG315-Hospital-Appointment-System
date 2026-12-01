using Hospital.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Hospital.Data;

/// <summary>
/// EF Core unit of work for the hospital domain. Table, key, relationship, index and check
/// constraint configuration lives here so the schema is fully described in one place and can be
/// created with <c>Database.EnsureCreated()</c> on PostgreSQL (Neon.tech) or the InMemory provider.
/// </summary>
public class HospitalDbContext(DbContextOptions<HospitalDbContext> options) : DbContext(options)
{
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<DoctorAvailability> DoctorAvailabilities => Set<DoctorAvailability>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Patient>(entity =>
        {
            entity.ToTable("Patients", t =>
                t.HasCheckConstraint("CK_Patients_NationalId_11Digits", "\"NationalId\" ~ '^[0-9]{11}$'"));
            entity.HasKey(p => p.Id);
            entity.Property(p => p.FullName).HasMaxLength(100).IsRequired();
            entity.Property(p => p.NationalId).HasMaxLength(11).IsFixedLength().IsRequired();
            entity.Property(p => p.Phone).HasMaxLength(20).IsRequired();
            entity.Property(p => p.Email).HasMaxLength(150).IsRequired();
            entity.HasIndex(p => p.NationalId).IsUnique();
        });

        modelBuilder.Entity<Doctor>(entity =>
        {
            entity.ToTable("Doctors");
            entity.HasKey(d => d.Id);
            entity.Property(d => d.FullName).HasMaxLength(100).IsRequired();
            entity.Property(d => d.Department).HasMaxLength(60).IsRequired();
            entity.Property(d => d.Title).HasMaxLength(40).IsRequired();
            entity.HasIndex(d => d.Department);
        });

        modelBuilder.Entity<DoctorAvailability>(entity =>
        {
            entity.ToTable("DoctorAvailabilities", t =>
                t.HasCheckConstraint("CK_DoctorAvailabilities_TimeRange", "\"EndTime\" > \"StartTime\""));
            entity.HasKey(s => s.Id);
            entity.HasOne(s => s.Doctor)
                  .WithMany(d => d.Availabilities)
                  .HasForeignKey(s => s.DoctorId)
                  .OnDelete(DeleteBehavior.Cascade);
            // A doctor cannot have two slots starting at the same moment.
            entity.HasIndex(s => new { s.DoctorId, s.AvailableDate, s.StartTime }).IsUnique();
        });

        modelBuilder.Entity<Appointment>(entity =>
        {
            entity.ToTable("Appointments", t =>
                t.HasCheckConstraint("CK_Appointments_Status",
                    $"\"Status\" IN ('{AppointmentStatus.Confirmed}', '{AppointmentStatus.Cancelled}')"));
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Status).HasMaxLength(20).IsRequired();
            entity.Property(a => a.Notes).HasMaxLength(500);

            entity.HasOne(a => a.Patient)
                  .WithMany(p => p.Appointments)
                  .HasForeignKey(a => a.PatientId)
                  .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(a => a.Doctor)
                  .WithMany(d => d.Appointments)
                  .HasForeignKey(a => a.DoctorId)
                  .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(a => a.Availability)
                  .WithMany(s => s.Appointments)
                  .HasForeignKey(a => a.AvailabilityId)
                  .OnDelete(DeleteBehavior.Restrict);

            // Database-level double-booking guard: only ONE confirmed appointment per slot.
            // Concurrent BookAppointment calls that both pass the IsBooked check are rejected here.
            entity.HasIndex(a => a.AvailabilityId)
                  .IsUnique()
                  .HasFilter($"\"Status\" = '{AppointmentStatus.Confirmed}'")
                  .HasDatabaseName("IX_Appointments_AvailabilityId_Confirmed");
            entity.HasIndex(a => a.PatientId);
        });

        modelBuilder.Entity<NotificationLog>(entity =>
        {
            entity.ToTable("NotificationLogs");
            entity.HasKey(n => n.Id);
            entity.Property(n => n.Channel).HasMaxLength(100).IsRequired();
            entity.Property(n => n.EventType).HasMaxLength(60).IsRequired();
            entity.Property(n => n.MessagePayload).IsRequired();
            entity.HasIndex(n => n.ReceivedAt);
        });
    }
}
