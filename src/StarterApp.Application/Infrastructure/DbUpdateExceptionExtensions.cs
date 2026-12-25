using Npgsql;

namespace StarterApp.Application.Infrastructure;

public static class DbUpdateExceptionExtensions
{
    extension(DbUpdateException exception)
    {
        public bool IsUniqueConstraintViolation(string? constraintName = null) =>
            HasPostgresSqlState(exception, PostgresErrorCodes.UniqueViolation, constraintName);

        public bool IsForeignKeyViolation(string? constraintName = null) =>
            HasPostgresSqlState(exception, PostgresErrorCodes.ForeignKeyViolation, constraintName);

        public bool IsCheckConstraintViolation(string? constraintName = null) =>
            HasPostgresSqlState(exception, PostgresErrorCodes.CheckViolation, constraintName);

        public bool IsNotNullViolation =>
            FindPostgresException(exception)?.SqlState == PostgresErrorCodes.NotNullViolation;

        public bool IsStringTruncationViolation =>
            FindPostgresException(exception)?.SqlState == PostgresErrorCodes.StringDataRightTruncation;
    }

    // Text PostgreSQL cannot hold, a NUL in all but a contrived case: what was sent is wrong, not the server. A read is refused so as well,
    // and with a PostgresException of its own.
    internal static bool HoldsTextPostgresRefuses(Exception exception) =>
        FindPostgresException(exception)?.SqlState is PostgresErrorCodes.CharacterNotInRepertoire or PostgresErrorCodes.UntranslatableCharacter;

    private static PostgresException? FindPostgresException(Exception exception)
    {
        for (Exception? current = exception; current != null; current = current.InnerException)
        {
            if (current is PostgresException postgresException)
                return postgresException;
        }

        return null;
    }

    private static bool HasPostgresSqlState(DbUpdateException exception, string sqlState, string? constraintName)
    {
        var postgresException = FindPostgresException(exception);
        if (postgresException?.SqlState != sqlState)
            return false;

        return string.IsNullOrWhiteSpace(constraintName)
            || string.Equals(postgresException.ConstraintName, constraintName, StringComparison.OrdinalIgnoreCase)
            || postgresException.MessageText.Contains(constraintName, StringComparison.OrdinalIgnoreCase);
    }
}
