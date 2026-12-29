using System.Text.Json;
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

    public GameMatch CreateMatch(MatchRequestDto request, string? ownerId = null)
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
        if (ownerId is not null)
            _db.MatchOwners.Add(new MatchOwner { GameMatchId = match.Id, UserId = ownerId });
        _db.SaveChanges();
        return match;
    }

    public string? GetOwnerId(string matchId) =>
        _db.MatchOwners.Where(o => o.GameMatchId == matchId).Select(o => o.UserId).FirstOrDefault();

    public static bool CanEdit(string? ownerId, string? userId) => ownerId is null || ownerId == userId;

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

    public bool AddPlayer(string matchId, string playerName, out GamePlayer? newPlayer)
    {
        newPlayer = WithLockedMatch(matchId, match =>
        {
            if (match is null || match.IsFinished || match.PlayersLocked) return null;
            if (match.Players.Count >= MatchLimits.Players) return null;
            if (match.MaxPlayers > 0 && match.Players.Count >= match.MaxPlayers) return null;
            if (match.Players.Any(p => p.Name.Equals(playerName.Trim(), StringComparison.OrdinalIgnoreCase))) return null;

            var player = new GamePlayer
            {
                Id = Guid.CreateVersion7(),
                Name = playerName.Trim(),
                Score = match.StartScore,
                GameMatchId = matchId
            };
            _db.Players.Add(player);
            return player;
        });
        return newPlayer != null;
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
        var name = newName.Trim();
        updated = WithLockedMatch(matchId, match =>
        {
            var player = match?.Players.FirstOrDefault(p => p.Id == playerId);
            if (player is null || match!.IsFinished) return null;
            if (match.Players.Any(p => p.Id != playerId && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return null;

            player.Name = name;
            foreach (var entry in _db.ScoreEntries.Where(e => e.GameMatchId == matchId && e.PlayerId == playerId))
                entry.PlayerName = name;
            return player;
        });
        return updated != null;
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
            if (GetRounds(matchId).Any(r => r.Scores.Any(s => s.EntryId == entryId))) return null;

            player.Score = latest.ScoreBefore;
            _db.ScoreEntries.Remove(latest);
            return player;
        });
        return updated != null;
    }

    public List<RoundDto> GetRounds(string matchId) =>
        _db.MatchRounds.AsNoTracking().Where(r => r.GameMatchId == matchId).OrderBy(r => r.Number).ToList()
            .Select(r => new RoundDto { Number = r.Number, Scores = JsonSerializer.Deserialize<List<RoundScoreDto>>(r.Scores)! })
            .ToList();

    public bool AddRound(string matchId, RoundRequestDto request) =>
        WithLockedMatchAndPlayers(matchId, match =>
        {
            if (match is null || match.IsFinished || request.Number != _db.MatchRounds.Count(r => r.GameMatchId == matchId) + 1) return false;
            if (CardGames.Check(match, request.Players) is not null) return false;

            var scores = new List<RoundScoreDto>();
            foreach (var played in request.Players)
            {
                var points = CardGames.Points(match, played);
                var (_, entry) = ChangeScore(match.Players.First(p => p.Id == played.PlayerId), null, points, "increase");
                scores.Add(new RoundScoreDto
                {
                    PlayerId = played.PlayerId,
                    Bid = played.Bid,
                    Made = played.Made,
                    Hearts = played.Hearts,
                    HasQueen = played.HasQueen,
                    HasTen = played.HasTen,
                    Points = points,
                    EntryId = entry?.Id
                });
            }
            _db.MatchRounds.Add(new MatchRound { GameMatchId = matchId, Number = request.Number, Scores = JsonSerializer.Serialize(scores) });
            return true;
        });

    // Only the last round, and only when no score was changed by hand after it.
    public bool UndoRound(string matchId, int number) =>
        WithLockedMatchAndPlayers(matchId, match =>
        {
            var round = GetRounds(matchId).LastOrDefault();
            if (match is null || match.IsFinished || round?.Number != number) return false;

            var entryIds = round.Scores.Select(s => s.EntryId).OfType<Guid>().ToList();
            var entries = _db.ScoreEntries.Where(e => entryIds.Contains(e.Id)).ToList();
            foreach (var entry in entries)
            {
                var player = match.Players.FirstOrDefault(p => p.Id == entry.PlayerId);
                if (player is null || _db.ScoreEntries.Any(e => e.PlayerId == entry.PlayerId && e.GameMatchId == matchId && e.Timestamp > entry.Timestamp)) return false;
            }

            foreach (var entry in entries)
                match.Players.First(p => p.Id == entry.PlayerId).Score = entry.ScoreBefore;
            _db.ScoreEntries.RemoveRange(entries);
            _db.MatchRounds.Remove(_db.MatchRounds.First(r => r.GameMatchId == matchId && r.Number == number));
            return true;
        });

    private T WithLockedMatchAndPlayers<T>(string matchId, Func<GameMatch?, T> change)
    {
        var matches = _db.Matches.Where(m => m.Id == matchId);
        return WithLock(
            () =>
            {
                matches.ExecuteUpdate(s => s.SetProperty(m => m.IsFinished, m => m.IsFinished));
                _db.Players.Where(p => p.GameMatchId == matchId).ExecuteUpdate(s => s.SetProperty(p => p.Score, p => p.Score));
            },
            () => change(matches.Include(m => m.Players).FirstOrDefault()));
    }

    private T WithLockedPlayer<T>(string matchId, Guid playerId, Func<GamePlayer?, T> change)
    {
        var players = _db.Players.Where(p => p.Id == playerId && p.GameMatchId == matchId);
        return WithLock(
            () => players.ExecuteUpdate(s => s.SetProperty(p => p.Score, p => p.Score)),
            () => change(players.FirstOrDefault()));
    }

    private T WithLockedMatch<T>(string matchId, Func<GameMatch?, T> change)
    {
        var matches = _db.Matches.Where(m => m.Id == matchId);
        return WithLock(
            () => matches.ExecuteUpdate(s => s.SetProperty(m => m.IsFinished, m => m.IsFinished)),
            () => change(matches.Include(m => m.Players).FirstOrDefault()));
    }

    // Locks the row, so that simultaneous changes wait for each other instead of overwriting each other.
    private T WithLock<T>(Action lockRow, Func<T> change)
    {
        return _db.Database.CreateExecutionStrategy().Execute(() =>
        {
            _db.ChangeTracker.Clear();
            using var transaction = _db.Database.BeginTransaction();
            lockRow();
            var result = change();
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
            player.Score = Math.Clamp(newScore.Value, -MatchLimits.Score, MatchLimits.Score);
        else if (amount.HasValue && !string.IsNullOrWhiteSpace(operation))
        {
            var sum = operation == "decrease" ? (long)scoreBefore - amount.Value : (long)scoreBefore + amount.Value;
            player.Score = (int)Math.Clamp(sum, -MatchLimits.Score, MatchLimits.Score);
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
