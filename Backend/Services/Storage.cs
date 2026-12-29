using Backend.Database;
using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

public class Storage
{
    private const string UserFull = "Your storage is full. Remove matches from My matches to free space.";
    private const string AppFull = "The app's storage is full, so nothing new can be saved right now. Your saved matches still work.";

    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaxAgeWhenFull = TimeSpan.FromSeconds(3);

    private readonly AppDbContext _db;
    private readonly StorageMeter _meter;

    public Storage(AppDbContext db, StorageMeter meter)
    {
        _db = db;
        _meter = meter;
    }

    public async Task<StorageLimits> GetLimits() =>
        await _db.StorageLimits.AsNoTracking().SingleOrDefaultAsync() ?? new StorageLimits();

    public async Task SetLimits(long perUser, long total)
    {
        var updated = await _db.StorageLimits.ExecuteUpdateAsync(s =>
            s.SetProperty(l => l.PerUserBytes, perUser).SetProperty(l => l.TotalBytes, total));
        if (updated > 0) return;

        _db.StorageLimits.Add(new StorageLimits { PerUserBytes = perUser, TotalBytes = total });
        await _db.SaveChangesAsync();
    }

    public Task<StorageUse> GetUse() => _meter.Get(TimeSpan.Zero);

    // A new match can be large, so it needs a new measurement. A score is small, and there are many of them.
    public async Task<string?> FindProblem(string? userId, bool isNewMatch)
    {
        var limits = await GetLimits();
        var problem = Compare(await _meter.Get(isNewMatch ? TimeSpan.Zero : MaxAge), limits, userId);
        return problem is null || isNewMatch ? problem : Compare(await _meter.Get(MaxAgeWhenFull), limits, userId);
    }

    private static string? Compare(StorageUse use, StorageLimits limits, string? userId)
    {
        if (userId is not null && use.UsedBy(userId) >= limits.PerUserBytes) return UserFull;
        return use.Total >= limits.TotalBytes ? AppFull : null;
    }
}
