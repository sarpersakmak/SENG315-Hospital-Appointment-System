using Hospital.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Hospital.Data.Seeding;

public sealed record SeedResult(int DoctorsAdded, int SlotsAdded);

/// <summary>
/// Seeds doctors across four departments and keeps a rolling window of upcoming slots.
/// It runs on every startup and only adds what is missing, so a long-running deployment
/// (e.g. the week after the presentation) always has future slots to book.
/// </summary>
public static class DbSeeder
{
    /// <summary>Four weeks of Monday–Friday slots are always open for booking.</summary>
    public const int DefaultBusinessDays = 20;

    public static readonly IReadOnlyList<(string FullName, string Title, string Department)> Doctors =
    [
        ("Deniz Cantürk",         "Prof. Dr.",        "Cardiology"),
        ("Alperen Sarıerikli",    "Spec. Dr.",        "Cardiology"),
        ("Elif Kurtaran Özbudak", "Assoc. Prof. Dr.", "Neurology"),
        ("Kasım Murat Karakaya",  "Spec. Dr.",        "Neurology"),
        ("Elif Ünal Çayır",       "Op. Dr.",          "Orthopedics"),
        ("Elif Bengü Saraç",      "Op. Dr.",          "Orthopedics"),
        ("Can Öztürk",            "Spec. Dr.",        "Dermatology"),
    ];

    /// <summary>30-minute slots: four in the morning, four in the afternoon.</summary>
    public static readonly IReadOnlyList<TimeOnly> SlotStartTimes =
    [
        new(9, 0), new(9, 30), new(10, 0), new(10, 30),
        new(13, 30), new(14, 0), new(14, 30), new(15, 0),
    ];

    public static readonly TimeSpan SlotLength = TimeSpan.FromMinutes(30);

    public static async Task<SeedResult> SeedAsync(
        HospitalDbContext db, DateOnly today, int businessDays = DefaultBusinessDays, CancellationToken ct = default)
    {
        var doctorsAdded = 0;
        if (!await db.Doctors.AnyAsync(ct))
        {
            db.Doctors.AddRange(Doctors.Select(d => new Doctor
            {
                FullName = d.FullName,
                Title = d.Title,
                Department = d.Department,
            }));
            doctorsAdded = await db.SaveChangesAsync(ct);
        }

        var days = NextBusinessDays(today, businessDays);
        var first = days[0];
        var last = days[^1];

        var doctorIds = await db.Doctors.Select(d => d.Id).ToListAsync(ct);
        var alreadyScheduled = (await db.DoctorAvailabilities
                .Where(s => s.AvailableDate >= first && s.AvailableDate <= last)
                .Select(s => new { s.DoctorId, s.AvailableDate })
                .Distinct()
                .ToListAsync(ct))
            .Select(x => (x.DoctorId, x.AvailableDate))
            .ToHashSet();

        var newSlots = new List<DoctorAvailability>();
        foreach (var doctorId in doctorIds)
        foreach (var day in days)
        {
            if (alreadyScheduled.Contains((doctorId, day))) continue;
            newSlots.AddRange(SlotStartTimes.Select(start => new DoctorAvailability
            {
                DoctorId = doctorId,
                AvailableDate = day,
                StartTime = start,
                EndTime = start.Add(SlotLength),
                IsBooked = false,
            }));
        }

        if (newSlots.Count > 0)
        {
            db.DoctorAvailabilities.AddRange(newSlots);
            await db.SaveChangesAsync(ct);
        }

        return new SeedResult(doctorsAdded, newSlots.Count);
    }

    /// <summary>The next <paramref name="count"/> Monday–Friday dates strictly after <paramref name="today"/>.</summary>
    public static IReadOnlyList<DateOnly> NextBusinessDays(DateOnly today, int count)
    {
        var result = new List<DateOnly>(count);
        var day = today;
        while (result.Count < count)
        {
            day = day.AddDays(1);
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) result.Add(day);
        }
        return result;
    }
}
