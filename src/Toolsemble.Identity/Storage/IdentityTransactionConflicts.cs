using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Toolsemble.Identity;

/// <summary>Classifies retryable relational write conflicts without hiding unrelated database failures.</summary>
internal static class IdentityTransactionConflicts
{
    public static bool IsRetryable(Exception error) =>
        error is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure }
            or PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected }
            or SqliteException { SqliteErrorCode: 5 or 6 }
            or DbUpdateConcurrencyException
        || (error.InnerException is not null && IsRetryable(error.InnerException));
}
