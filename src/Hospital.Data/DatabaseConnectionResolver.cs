using Npgsql;

namespace Hospital.Data;

/// <summary>
/// Turns the connection settings a host gives us into an Npgsql connection string.
/// Neon.tech, Render and Railway hand out URLs such as
/// <c>postgresql://user:pass@ep-xyz.eu-central-1.aws.neon.tech/neondb?sslmode=require</c>,
/// which Npgsql cannot read directly.
/// </summary>
public static class DatabaseConnectionResolver
{
    /// <summary>
    /// <c>DATABASE_URL</c> wins over <c>ConnectionStrings:HospitalDb</c>.
    /// Returns <c>null</c> when neither is set, which means "use the InMemory provider".
    /// </summary>
    public static string? Resolve(string? databaseUrl, string? connectionString)
    {
        if (!string.IsNullOrWhiteSpace(databaseUrl)) return Normalize(databaseUrl);
        if (!string.IsNullOrWhiteSpace(connectionString)) return Normalize(connectionString);
        return null;
    }

    public static string Normalize(string value)
    {
        value = value.Trim();
        var isUrl = value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
                 || value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase);
        if (!isUrl) return value; // already "Host=...;Database=..." form

        var uri = new Uri(value);
        var userInfo = uri.UserInfo.Split(':', 2);

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
        };

        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length != 2) continue;
            var key = parts[0].ToLowerInvariant();
            var val = Uri.UnescapeDataString(parts[1]);

            if (key == "sslmode" && Enum.TryParse<SslMode>(val.Replace("-", ""), ignoreCase: true, out var sslMode))
                builder.SslMode = sslMode;
        }

        return builder.ConnectionString;
    }
}
