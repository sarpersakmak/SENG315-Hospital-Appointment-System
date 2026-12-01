using Hospital.Data;
using Microsoft.EntityFrameworkCore;

namespace Hospital.Tests.TestSupport;

/// <summary>A fresh, isolated EF Core InMemory database per test.</summary>
public sealed class InMemoryDbContextFactory : IDbContextFactory<HospitalDbContext>
{
    private readonly DbContextOptions<HospitalDbContext> _options;

    public InMemoryDbContextFactory(string? databaseName = null)
    {
        _options = new DbContextOptionsBuilder<HospitalDbContext>()
            .UseInMemoryDatabase(databaseName ?? $"hospital-tests-{Guid.NewGuid()}")
            .Options;
    }

    public HospitalDbContext CreateDbContext() => new(_options);
}
