using Backend.Database;
using Backend.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Shared;
using Xunit;

namespace Tests;

public class MatchCleanupTests : IDisposable
{
    private static readonly DateTime Now = DateTime.UtcNow;

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"scorecounter-test-{Guid.NewGuid():N}.db");

    public MatchCleanupTests()
    {
        using var db = NewDb();
        db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    [Fact]
    public async Task OldGuestMatch_IsDeletedWithItsPlayersAndHistory()
    {
        Create(createdDaysAgo: 200, scoreDaysAgo: 91);

        Assert.Equal(1, await Clean());

        using var db = NewDb();
        Assert.Empty(db.Matches);
        Assert.Empty(db.Players);
        Assert.Empty(db.ScoreEntries);
    }

    [Theory]
    [InlineData(89, null)]
    [InlineData(200, 89)]
    public async Task MatchInUse_IsKept(int createdDaysAgo, int? scoreDaysAgo)
    {
        var id = Create(createdDaysAgo, scoreDaysAgo);
        Create(createdDaysAgo: 200, scoreDaysAgo: null);

        Assert.Equal(1, await Clean());

        using var db = NewDb();
        Assert.Equal(id, db.Matches.Include(m => m.Players).Single(m => m.Players.Count == 2).Id);
        Assert.Equal(scoreDaysAgo is null ? 0 : 1, db.ScoreEntries.Count());
    }

    [Fact]
    public async Task MatchOfAnAccount_IsKept()
    {
        var id = Create(createdDaysAgo: 1000, scoreDaysAgo: 900);
        using (var db = NewDb())
        {
            db.Users.Add(new AppUser { Id = "user", UserName = "anna", NormalizedEmail = "A@B.SE" });
            db.SaveChanges();
            Assert.True(new PlayerLinks(db).TryLink(id, db.Players.First().Id, "user"));
        }

        Assert.Equal(0, await Clean());
    }

    [Fact]
    public async Task MatchOwnedByAnAccount_IsKept()
    {
        var id = Create(createdDaysAgo: 1000, scoreDaysAgo: 900);
        using (var db = NewDb())
        {
            db.Users.Add(new AppUser { Id = "user", UserName = "anna", NormalizedEmail = "A@B.SE" });
            db.MatchOwners.Add(new MatchOwner { GameMatchId = id, UserId = "user" });
            db.SaveChanges();
        }

        Assert.Equal(0, await Clean());
    }

    [Fact]
    public async Task ManyMatches_AreAllDeleted()
    {
        using (var db = NewDb())
        {
            for (var i = 0; i < 1201; i++)
                db.Matches.Add(new GameMatch { Id = $"Old{i}", CreatedAt = Now.AddDays(-91) });
            db.SaveChanges();
        }

        Assert.Equal(1201, await Clean());
    }

    private async Task<int> Clean()
    {
        using var db = NewDb();
        return await MatchCleanup.DeleteOldGuestMatches(db, Now);
    }

    private string Create(int createdDaysAgo, int? scoreDaysAgo)
    {
        using var db = NewDb();
        var match = new MatchStore(db).CreateMatch(new MatchRequestDto { GameName = "Test", PlayerNames = ["Anna", "Bo"] });
        match.CreatedAt = Now.AddDays(-createdDaysAgo);
        if (scoreDaysAgo is { } days)
            db.ScoreEntries.Add(new ScoreEntry { GameMatchId = match.Id, PlayerId = match.Players[0].Id, Timestamp = Now.AddDays(-days) });
        db.SaveChanges();
        return match.Id;
    }

    private AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_path}").Options);
}
