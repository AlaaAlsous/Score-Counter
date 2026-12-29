using Backend.Database;
using Backend.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Shared;
using Xunit;

namespace Tests;

public class DatabaseSetupTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"scorecounter-test-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    [Fact]
    public void CreateMissingTables_KeepsTheOldMatches()
    {
        string id;
        using (var db = NewDb())
        {
            db.Database.EnsureCreated();
            id = new MatchStore(db).CreateMatch(new MatchRequestDto { GameName = "Old", PlayerNames = ["Anna"] }).Id;
            db.Database.ExecuteSqlRaw("""
                DROP TABLE PlayerLinks;
                DROP TABLE MatchOwners;
                DROP TABLE MatchRounds;
                DROP TABLE AspNetUserClaims;
                DROP TABLE AspNetUserLogins;
                DROP TABLE AspNetUserTokens;
                DROP TABLE AspNetUsers;
                DROP TABLE DataProtectionKeys;
                DROP TABLE AppSettings;
                DROP TABLE Invites;
                """);
        }

        for (var start = 0; start < 2; start++)
        {
            using var db = NewDb();
            DatabaseSetup.CreateMissingTables(db);
        }

        using var upgraded = NewDb();
        var player = upgraded.Matches.Include(m => m.Players).Single(m => m.Id == id).Players.Single();
        upgraded.Users.Add(new AppUser { Id = "user", UserName = "anna", NormalizedEmail = "A@B.SE" });
        upgraded.SaveChanges();
        Assert.True(new PlayerLinks(upgraded).TryLink(id, player.Id, "user"));

        upgraded.Users.Add(new AppUser { UserName = "other", NormalizedEmail = "A@B.SE" });
        Assert.Throws<DbUpdateException>(() => upgraded.SaveChanges());
    }

    private AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_path}").Options);
}
