using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace Parking.Api.Infrastructure.Persistence;

public static class DbUpdateExceptionExtensions
{
    /// <summary>True when the database rejected a row because of a unique index.</summary>
    public static bool IsDuplicateKey(this DbUpdateException exception) =>
        exception.InnerException is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry };
}
