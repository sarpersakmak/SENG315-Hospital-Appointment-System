using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Hospital.Data;

/// <summary>
/// Lets <c>dotnet ef</c> tooling (migrations, scripts) build the context without starting the API.
/// Reads DATABASE_URL, falling back to the local docker-compose database.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<HospitalDbContext>
{
    public HospitalDbContext CreateDbContext(string[] args)
    {
        var connectionString = DatabaseConnectionResolver.Resolve(
            Environment.GetEnvironmentVariable("DATABASE_URL"),
            "Host=localhost;Port=5433;Database=hospitaldb;Username=hospital;Password=hospital_dev_pw");

        var options = new DbContextOptionsBuilder<HospitalDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new HospitalDbContext(options);
    }
}
