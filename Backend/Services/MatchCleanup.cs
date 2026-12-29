using Backend.Database;
using Microsoft.EntityFrameworkCore;
using Shared;

namespace Backend.Services;

public class MatchCleanup : BackgroundService
{
    private const int BatchSize = 500;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MatchCleanup> _logger;

    public MatchCleanup(IServiceScopeFactory scopeFactory, ILogger<MatchCleanup> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
        do
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var count = await DeleteOldGuestMatches(scope.ServiceProvider.GetRequiredService<AppDbContext>(), DateTime.UtcNow);
                _logger.LogInformation("Deleted {Count} old guest matches", count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not delete old guest matches");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public static async Task<int> DeleteOldGuestMatches(AppDbContext db, DateTime now)
    {
        var limit = now.AddDays(-MatchLimits.GuestMatchDays);
        var old = db.Matches
            .Where(m => m.CreatedAt < limit
                && !db.PlayerLinks.Any(l => l.GameMatchId == m.Id)
                && !db.MatchOwners.Any(o => o.GameMatchId == m.Id)
                && !db.ScoreEntries.Any(e => e.GameMatchId == m.Id && e.Timestamp >= limit))
            .Select(m => m.Id);

        var count = 0;
        while (await old.Take(BatchSize).ToListAsync() is { Count: > 0 } ids)
        {
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync();
                await db.ScoreEntries.Where(e => ids.Contains(e.GameMatchId)).ExecuteDeleteAsync();
                await db.Players.Where(p => ids.Contains(p.GameMatchId)).ExecuteDeleteAsync();
                await db.Matches.Where(m => ids.Contains(m.Id)).ExecuteDeleteAsync();
                await transaction.CommitAsync();
            });
            count += ids.Count;
        }
        return count;
    }
}
