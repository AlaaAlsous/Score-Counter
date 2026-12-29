using Backend.Database;
using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

public record StorageUse(DateTime MeasuredAt, long Total, Dictionary<string, long> PerUser)
{
    public long UsedBy(string userId) => PerUser.GetValueOrDefault(userId);
}

// Remembers the last measurement, so that a tap on a score does not read the whole database.
public class StorageMeter
{
    // What a row takes in PostgreSQL besides its texts, with its index.
    private const int RowBytes = 150;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private StorageUse? _last;

    public StorageMeter(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task<StorageUse> Get(TimeSpan maxAge)
    {
        var oldest = DateTime.UtcNow - maxAge;
        if (_last is { } last && last.MeasuredAt >= oldest) return last;

        await _lock.WaitAsync();
        try
        {
            if (_last is null || _last.MeasuredAt < oldest) _last = await Measure();
            return _last;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<StorageUse> Measure()
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var measuredAt = DateTime.UtcNow;
        var sizes = Sizes(db);

        var totalSql = $"""SELECT CAST(COALESCE(SUM("Bytes"), 0) AS bigint) AS "Value" FROM ({sizes}) AS sizes""";
        var total = await db.Database.SqlQueryRaw<long>(totalSql).SingleAsync();

        // A match counts for everyone who has it in My matches, but only once each.
        var usersSql = $"""
            SELECT mine."UserId", CAST(SUM(sizes."Bytes") AS bigint) AS "Bytes"
            FROM (
                SELECT "UserId", "GameMatchId" FROM "PlayerLinks"
                UNION
                SELECT "UserId", "GameMatchId" FROM "MatchOwners"
            ) AS mine
            JOIN ({sizes}) AS sizes ON sizes."MatchId" = mine."GameMatchId"
            GROUP BY mine."UserId"
            """;
        var users = await db.Database.SqlQueryRaw<UserBytes>(usersSql).ToListAsync();
        return new StorageUse(measuredAt, total, users.ToDictionary(u => u.UserId, u => u.Bytes));
    }

    private static string Sizes(AppDbContext db)
    {
        var length = db.Database.IsSqlServer() ? "DATALENGTH" : "OCTET_LENGTH";
        string Table(string name, string matchId, params string[] texts) =>
            $"""SELECT "{matchId}" AS "MatchId", CAST({RowBytes} + {string.Join(" + ", texts.Append(matchId).Select(t => $"{length}(\"{t}\")"))} AS bigint) AS "Bytes" FROM "{name}" """;

        return string.Join("UNION ALL ",
            Table("Matches", "Id", "GameName", "OriginalPlayerNames"),
            Table("Players", "GameMatchId", "Name"),
            Table("ScoreEntries", "GameMatchId", "PlayerName"),
            Table("MatchRounds", "GameMatchId", "Scores"));
    }

    private record UserBytes(string UserId, long Bytes);
}
