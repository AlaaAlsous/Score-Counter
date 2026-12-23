using Backend.Database;
using Backend.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Shared;
using Xunit;

namespace Tests;

public class MatchStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"scorecounter-test-{Guid.NewGuid():N}.db");

    public MatchStoreTests()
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
    public void Players_KeepTheirOrder()
    {
        var names = Enumerable.Range(1, 20).Select(i => $"P{i}").ToList();

        var match = Load(Create(names).Id);

        Assert.Equal(names, match.Players.Select(p => p.Name));
    }

    [Fact]
    public void OriginalPlayerNames_CanContainCommas()
    {
        var match = Load(Create(["Svensson, Anna", "Bo"]).Id);

        Assert.Equal(["Svensson, Anna", "Bo"], match.OriginalPlayerNames);
    }

    [Fact]
    public void OriginalPlayerNames_ReadsTheOldCommaFormat()
    {
        var id = Create(["X"]).Id;
        using (var db = NewDb())
            db.Database.ExecuteSql($"UPDATE Matches SET OriginalPlayerNames = 'Anna,Bo' WHERE Id = {id}");

        Assert.Equal(["Anna", "Bo"], Load(id).OriginalPlayerNames);
    }

    [Fact]
    public async Task UpdatePlayerScore_AddsUpSimultaneousChanges()
    {
        var match = Create(["Anna"]);
        var playerId = match.Players[0].Id;

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => Add(match.Id, playerId, 1))));

        Assert.Equal(20, Load(match.Id).Players[0].Score);
    }

    [Fact]
    public void UndoScore_RestoresTheScoreAndRemovesTheEntry()
    {
        var match = Create(["Anna"]);
        var playerId = match.Players[0].Id;
        Add(match.Id, playerId, 5);
        var last = Add(match.Id, playerId, -2);

        Assert.True(Undo(match.Id, last.Id));

        Assert.Equal(5, Load(match.Id).Players[0].Score);
        Assert.Equal([5], History(match.Id).Select(e => e.Delta));
    }

    [Fact]
    public void UndoScore_OnlyUndoesThePlayersLatestChange()
    {
        var match = Create(["Anna", "Bo"]);
        var first = Add(match.Id, match.Players[0].Id, 5);
        Add(match.Id, match.Players[0].Id, 1);
        var other = Add(match.Id, match.Players[1].Id, 3);

        Assert.False(Undo(match.Id, first.Id));
        Assert.False(Undo("another-match", other.Id));
        Assert.True(Undo(match.Id, other.Id));
        Assert.False(Undo(match.Id, other.Id));

        Assert.Equal([6, 0], Load(match.Id).Players.Select(p => p.Score));
    }

    private AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_path}").Options);

    private GameMatch Create(List<string> names)
    {
        using var db = NewDb();
        return new MatchStore(db).CreateMatch(new MatchRequestDto { GameName = "Test", PlayerNames = names });
    }

    private GameMatch Load(string id)
    {
        using var db = NewDb();
        Assert.True(new MatchStore(db).TryGetMatch(id, out var match));
        return match!;
    }

    private ScoreEntry Add(string matchId, Guid playerId, int amount)
    {
        using var db = NewDb();
        Assert.True(new MatchStore(db).UpdatePlayerScore(matchId, playerId, null, amount, "increase", out _, out var entry));
        return entry!;
    }

    private bool Undo(string matchId, Guid entryId)
    {
        using var db = NewDb();
        return new MatchStore(db).UndoScore(matchId, entryId, out _);
    }

    private List<ScoreEntry> History(string matchId)
    {
        using var db = NewDb();
        return new MatchStore(db).GetScoreHistory(matchId);
    }
}
