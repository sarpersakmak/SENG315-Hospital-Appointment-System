using Hospital.Data.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hospital.Data;

public enum DatabaseProvider { PostgreSql, InMemory }

/// <summary>Which provider the running instance uses (shown by the /health endpoint).</summary>
public sealed record DatabaseInfo(DatabaseProvider Provider);

public static class DataServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IDbContextFactory{HospitalDbContext}"/>. With a connection string the
    /// app uses PostgreSQL through Npgsql; without one it falls back to the EF Core InMemory provider,
    /// which is handy for a quick local run and for integration tests.
    /// </summary>
    public static IServiceCollection AddHospitalData(
        this IServiceCollection services, string? connectionString, string inMemoryDatabaseName = "HospitalDb")
    {
        var provider = connectionString is null ? DatabaseProvider.InMemory : DatabaseProvider.PostgreSql;
        services.AddSingleton(new DatabaseInfo(provider));

        services.AddDbContextFactory<HospitalDbContext>(options =>
        {
            if (provider == DatabaseProvider.InMemory)
                options.UseInMemoryDatabase(inMemoryDatabaseName);
            else
                options.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure(maxRetryCount: 3));
        });

        return services;
    }

    /// <summary>
    /// Creates the schema (<c>EnsureCreated</c>) and seeds reference data. Retries because a
    /// serverless database (Neon.tech) may need a few seconds to wake up on a cold start.
    /// </summary>
    public static async Task InitializeHospitalDatabaseAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        var factory = services.GetRequiredService<IDbContextFactory<HospitalDbContext>>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Hospital.Data.Initializer");
        var provider = services.GetRequiredService<DatabaseInfo>().Provider;
        const int maxAttempts = 6;

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var db = await factory.CreateDbContextAsync(ct);
                var created = await db.Database.EnsureCreatedAsync(ct);
                var seed = await DbSeeder.SeedAsync(db, HospitalClock.Today, ct: ct);
                logger.LogInformation(
                    "Database ready ({Provider}). Schema created: {Created}. Seeded {Doctors} doctor(s) and {Slots} slot(s).",
                    provider, created, seed.DoctorsAdded, seed.SlotsAdded);
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts && !ct.IsCancellationRequested)
            {
                var delay = TimeSpan.FromSeconds(attempt * 2);
                logger.LogWarning(ex, "Database initialization attempt {Attempt}/{Max} failed. Retrying in {Delay}s.",
                    attempt, maxAttempts, delay.TotalSeconds);
                await Task.Delay(delay, ct);
            }
        }
    }
}
