using Microsoft.EntityFrameworkCore;
using Shared;
using Backend.Database;

namespace Backend.Services;

public class MatchStore
{
    private readonly AppDbContext _db;

    public MatchStore(AppDbContext db)
    {
        _db = db;
    }

    private string GenerateUniqueId()
    {
        var rnd = Random.Shared;

        for (int i = 0; i < 20; i++)
        {
            var id = IdGenerator.Generate(rnd);

            if (!_db.Matches.Any(m => m.Id == id))
                return id;
        }
        return Guid.NewGuid().ToString("N")[..12];
    }

    public GameMatch CreateMatch(MatchRequestDto request)
    {
        var playerNames = request.PlayerNames?
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .ToList() ?? new List<string>();

        var now = DateTimeOffset.UtcNow;
        var match = new GameMatch
        {
            Id = GenerateUniqueId(),
            GameName = request.GameName,
            HighScoreWins = request.HighScoreWins,
            MaxPlayers = request.MaxPlayers,
            PlayersLocked = request.PlayersLocked,
            StartScore = request.StartScore,
            MaxScore = request.MaxScore,
            TwoTeamMode = request.TwoTeamMode,

            OriginalPlayerNames = playerNames.ToList(),
            Players = playerNames
                .Select((n, i) => new GamePlayer
                {
                    // Players are sorted by Id, so each one needs a later timestamp than the one before.
                    Id = Guid.CreateVersion7(now.AddMilliseconds(i)),
                    Name = n,
                    Score = request.StartScore,
                    Team = request.TwoTeamMode ? (i / 2) + 1 : 1
                })
                .ToList()
        };

        _db.Matches.Add(match);
        _db.SaveChanges();
        return match;
    }

    public bool TryGetMatch(string id, out GameMatch? match)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            match = null;
            return false;
        }

        match = _db.Matches
            .Include(m => m.Players)
            .FirstOrDefault(m => m.Id == id);

        match?.Players.Sort((a, b) => a.Id.CompareTo(b.Id));
        return match != null;
    }

    public bool UpdateMatch(string id, GameMatch updated)
    {
        if (string.IsNullOrWhiteSpace(id) || updated == null)
            return false;

        var existing = _db.Matches
            .Include(m => m.Players)
            .FirstOrDefault(m => m.Id == id);

        if (existing == null)
            return false;

        existing.IsFinished = updated.IsFinished;
        existing.PlayersLocked = updated.PlayersLocked;
        existing.HighScoreWins = updated.HighScoreWins;

        foreach (var updatedPlayer in updated.Players)
        {
            var existingPlayer = existing.Players.FirstOrDefault(p => p.Id == updatedPlayer.Id);
            if (existingPlayer != null)
                existingPlayer.Score = updatedPlayer.Score;
        }

        _db.SaveChanges();
        return true;
    }

    public bool AddPlayer(string matchId, string playerName, out GamePlayer? newPlayer)
    {
        newPlayer = null;
        var match = _db.Matches.Include(m => m.Players).FirstOrDefault(m => m.Id == matchId);
        if (match == null) return false;
        if (match.IsFinished || match.PlayersLocked) return false;
        if (match.MaxPlayers > 0 && match.Players.Count >= match.MaxPlayers) return false;
        if (match.Players.Any(p => p.Name.Equals(playerName, StringComparison.OrdinalIgnoreCase))) return false;

        newPlayer = new GamePlayer
        {
            Id = Guid.CreateVersion7(),
            Name = playerName.Trim(),
            Score = match.StartScore,
            GameMatchId = matchId,
            Team = match.TwoTeamMode ? 1 : 1
        };
        _db.Players.Add(newPlayer);
        _db.SaveChanges();
        return true;
    }


    public bool RemovePlayer(string matchId, Guid playerId, out GamePlayer? removed, out string playerName)
    {
        playerName = string.Empty;
        removed = _db.Players.FirstOrDefault(p => p.Id == playerId && p.GameMatchId == matchId);
        if (removed == null) return false;

        playerName = removed.Name;

        var historyEntries = _db.ScoreEntries.Where(e => e.GameMatchId == matchId && e.PlayerId == playerId);
        _db.ScoreEntries.RemoveRange(historyEntries);

        _db.Players.Remove(removed);
        _db.SaveChanges();
        return true;
    }

    public bool UpdatePlayerName(string matchId, Guid playerId, string newName, out GamePlayer? updated)
    {
        updated = null;
        var match = _db.Matches.Include(m => m.Players).FirstOrDefault(m => m.Id == matchId);
        if (match == null) return false;
        if (match.IsFinished) return false;

        updated = match.Players.FirstOrDefault(p => p.Id == playerId);
        if (updated == null) return false;

        if (match.Players.Any(p => p.Id != playerId && p.Name.Equals(newName, StringComparison.OrdinalIgnoreCase)))
            return false;

        updated.Name = newName.Trim();

        var entries = _db.ScoreEntries.Where(e => e.GameMatchId == matchId && e.PlayerId == playerId);
        foreach (var entry in entries)
            entry.PlayerName = newName.Trim();

        _db.SaveChanges();
        return true;
    }

    public bool FinishMatch(string matchId, out GameMatch? match)
    {
        match = _db.Matches.Include(m => m.Players).FirstOrDefault(m => m.Id == matchId);
        if (match == null) return false;

        match.IsFinished = true;
        _db.SaveChanges();
        return true;
    }

    public bool SetTwoTeamMode(string matchId, bool enabled, out GameMatch? match)
    {
        match = _db.Matches.Include(m => m.Players).FirstOrDefault(m => m.Id == matchId);
        if (match == null) return false;
        if (match.IsFinished) return false;

        match.TwoTeamMode = enabled;
        _db.SaveChanges();
        return true;
    }

    public bool UpdatePlayerTeam(string matchId, Guid playerId, int team, out GamePlayer? updated, out string errorMessage)
    {
        updated = null;
        errorMessage = string.Empty;

        if (team < 1 || team > 99)
        {
            errorMessage = "Team must be a positive number.";
            return false;
        }

        var match = _db.Matches.Include(m => m.Players).FirstOrDefault(m => m.Id == matchId);
        if (match == null) { errorMessage = "Match not found."; return false; }
        if (match.IsFinished) { errorMessage = "Match is finished and cannot be modified."; return false; }

        updated = match.Players.FirstOrDefault(p => p.Id == playerId);
        if (updated == null) { errorMessage = "Player not found."; return false; }
        if (updated.Team == team)
            return true;

        updated.Team = team;
        _db.SaveChanges();
        return true;
    }

    public bool UpdatePlayerScore(string matchId, Guid playerId, int? newScore, int? amount, string? operation, out GamePlayer? updated, out ScoreEntry? entry)
    {
        (updated, entry) = WithLockedPlayer(matchId, playerId, player => ChangeScore(player, newScore, amount, operation));
        return updated != null;
    }

    public bool UndoScore(string matchId, Guid entryId, out GamePlayer? updated)
    {
        updated = null;
        var playerId = _db.ScoreEntries
            .Where(e => e.Id == entryId && e.GameMatchId == matchId)
            .Select(e => (Guid?)e.PlayerId)
            .FirstOrDefault();
        if (playerId is null) return false;

        updated = WithLockedPlayer(matchId, playerId.Value, player =>
        {
            var latest = _db.ScoreEntries
                .Where(e => e.GameMatchId == matchId && e.PlayerId == playerId)
                .OrderByDescending(e => e.Timestamp)
                .FirstOrDefault();
            if (player is null || latest?.Id != entryId) return null;

            player.Score = latest.ScoreBefore;
            _db.ScoreEntries.Remove(latest);
            return player;
        });
        return updated != null;
    }

    // Locks the row, so that simultaneous changes are added up instead of overwriting each other.
    private T WithLockedPlayer<T>(string matchId, Guid playerId, Func<GamePlayer?, T> change)
    {
        return _db.Database.CreateExecutionStrategy().Execute(() =>
        {
            _db.ChangeTracker.Clear();
            using var transaction = _db.Database.BeginTransaction();

            var players = _db.Players.Where(p => p.Id == playerId && p.GameMatchId == matchId);
            players.ExecuteUpdate(s => s.SetProperty(p => p.Score, p => p.Score));

            var result = change(players.FirstOrDefault());
            _db.SaveChanges();
            transaction.Commit();
            return result;
        });
    }

    private (GamePlayer? Player, ScoreEntry? Entry) ChangeScore(GamePlayer? player, int? newScore, int? amount, string? operation)
    {
        if (player == null) return (null, null);

        var scoreBefore = player.Score;

        if (newScore.HasValue)
            player.Score = newScore.Value;
        else if (amount.HasValue && !string.IsNullOrWhiteSpace(operation))
        {
            var sum = operation == "decrease" ? (long)scoreBefore - amount.Value : (long)scoreBefore + amount.Value;
            player.Score = (int)Math.Clamp(sum, int.MinValue, int.MaxValue);
        }

        if (player.Score == scoreBefore) return (player, null);

        var entry = new ScoreEntry
        {
            GameMatchId = player.GameMatchId,
            PlayerId = player.Id,
            PlayerName = player.Name,
            ScoreBefore = scoreBefore,
            ScoreAfter = player.Score,
            Delta = player.Score - scoreBefore,
            Timestamp = DateTime.UtcNow
        };
        _db.ScoreEntries.Add(entry);
        return (player, entry);
    }

    public List<ScoreEntry> GetScoreHistory(string matchId)
    {
        return _db.ScoreEntries
            .Where(e => e.GameMatchId == matchId)
            .OrderByDescending(e => e.Timestamp)
            .ToList();
    }

    public bool CheckNameForUniqueness(string matchId, string newName, string playerId)
    {
        if (!Guid.TryParse(playerId, out var playerGuid))
            return false;

        var match = _db.Matches
            .Include(m => m.Players)
            .FirstOrDefault(m => m.Id == matchId);

        if (match == null)
            return false;

        var trimmedName = newName.Trim();

        var exists = match.Players.Any(p =>
            p.Id != playerGuid &&
            p.Name.Equals(trimmedName, StringComparison.OrdinalIgnoreCase));

        return !exists;
    }
}
