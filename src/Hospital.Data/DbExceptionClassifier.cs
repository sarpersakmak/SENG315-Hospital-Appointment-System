using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Hospital.Data;

/// <summary>Maps provider-specific database errors to domain meaning, so upper layers stay provider-agnostic.</summary>
public static class DbExceptionClassifier
{
    /// <summary>PostgreSQL SQLSTATE 23505 = unique_violation.</summary>
    public static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
