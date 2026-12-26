using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services.Map;

/// <summary>
/// Adds the merchant map's tables (specs/048) to a SQLite development database made before they existed; EnsureCreated never
/// changes one. Taken from the model, so it can't differ from it. Postgres gets them from the AddMerchantMap migration.
/// </summary>
public static class MapSqliteTables
{
    public static async Task CreateMissingAsync(DigiPayDbContext db)
    {
        foreach (var statement in db.Database.GenerateCreateScript().Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var sql = statement.StartsWith("CREATE TABLE \"Map", StringComparison.Ordinal) ? statement.Replace("CREATE TABLE", "CREATE TABLE IF NOT EXISTS")
                : !statement.Contains("\" ON \"Map", StringComparison.Ordinal) ? null
                : statement.StartsWith("CREATE UNIQUE INDEX", StringComparison.Ordinal) ? statement.Replace("CREATE UNIQUE INDEX", "CREATE UNIQUE INDEX IF NOT EXISTS")
                : statement.Replace("CREATE INDEX", "CREATE INDEX IF NOT EXISTS");
            if (sql is not null) await db.Database.ExecuteSqlRawAsync(sql);
        }
    }
}
