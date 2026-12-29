using Backend.Database;
using Microsoft.EntityFrameworkCore;
using Shared;

namespace Backend.Services;

public class PlayerLinks
{
    private const int PageSize = 20;
    private readonly AppDbContext _db;

    public PlayerLinks(AppDbContext db)
    {
        _db = db;
    }

    public MatchLinksDto GetLinks(string matchId, string userId)
    {
        var links = _db.PlayerLinks.AsNoTracking().Where(l => l.GameMatchId == matchId).ToList();
        return new MatchLinksDto
        {
            MyPlayerId = links.FirstOrDefault(l => l.UserId == userId)?.PlayerId,
            LinkedPlayerIds = links.Select(l => l.PlayerId).ToList()
        };
    }

    public bool TryLink(string matchId, Guid playerId, string userId)
    {
        if (!_db.Players.Any(p => p.Id == playerId && p.GameMatchId == matchId)) return false;
        if (_db.PlayerLinks.Any(l => l.PlayerId == playerId || (l.GameMatchId == matchId && l.UserId == userId))) return false;

        _db.PlayerLinks.Add(new PlayerLink { PlayerId = playerId, GameMatchId = matchId, UserId = userId });
        try
        {
            _db.SaveChanges();
            return true;
        }
        catch (DbUpdateException)
        {
            // Someone else took the player, or removed it, after the checks above.
            _db.ChangeTracker.Clear();
            return false;
        }
    }

    public bool Unlink(string matchId, string userId) =>
        _db.PlayerLinks.Where(l => l.GameMatchId == matchId && l.UserId == userId).ExecuteDelete() > 0;

    // The match stays for the others, like when an account is deleted.
    public async Task<bool> RemoveFromMyMatches(string matchId, string userId)
    {
        var owned = await _db.MatchOwners.Where(o => o.GameMatchId == matchId && o.UserId == userId).ExecuteDeleteAsync();
        var linked = await _db.PlayerLinks.Where(l => l.GameMatchId == matchId && l.UserId == userId).ExecuteDeleteAsync();
        return owned + linked > 0;
    }

    // Playing again with the same people keeps the match in everyone's history.
    public void Copy(string fromMatchId, IEnumerable<(Guid From, Guid To)> players, string toMatchId)
    {
        var userIds = _db.PlayerLinks.AsNoTracking()
            .Where(l => l.GameMatchId == fromMatchId)
            .ToDictionary(l => l.PlayerId, l => l.UserId);

        foreach (var (from, to) in players)
        {
            if (userIds.TryGetValue(from, out var userId))
                TryLink(toMatchId, to, userId);
        }
    }

    public MyMatchesDto GetMatches(string userId, int skip)
    {
        var page = _db.Matches.AsNoTracking()
            .Where(m => _db.PlayerLinks.Any(l => l.GameMatchId == m.Id && l.UserId == userId)
                || _db.MatchOwners.Any(o => o.GameMatchId == m.Id && o.UserId == userId))
            .OrderByDescending(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => m.Id)
            .Skip(Math.Max(0, skip))
            .Take(PageSize + 1)
            .ToList();

        var ids = page.Take(PageSize).ToList();
        var owned = _db.MatchOwners.Where(o => o.UserId == userId && ids.Contains(o.GameMatchId)).Select(o => o.GameMatchId).ToHashSet();
        var matches = _db.Matches.AsNoTracking().Include(m => m.Players)
            .Where(m => ids.Contains(m.Id))
            .ToDictionary(m => m.Id);
        var players = _db.PlayerLinks.AsNoTracking()
            .Where(l => l.UserId == userId && ids.Contains(l.GameMatchId))
            .ToDictionary(l => l.GameMatchId, l => l.PlayerId);

        return new MyMatchesDto
        {
            HasMore = page.Count > PageSize,
            Matches = ids.Select(id => ToDto(matches[id], players.TryGetValue(id, out var playerId) ? playerId : null, owned.Contains(id))).ToList()
        };
    }

    private static MyMatchDto ToDto(GameMatch match, Guid? playerId, bool isOwner)
    {
        match.Players.Sort((a, b) => a.Id.CompareTo(b.Id));
        var me = match.Players.FirstOrDefault(p => p.Id == playerId);
        var outcome = match.IsFinished ? MatchResults.Outcome(match) : null;
        return new MyMatchDto
        {
            Id = match.Id,
            GameName = match.GameName,
            CreatedAt = match.CreatedAt,
            IsFinished = match.IsFinished,
            IsOwner = isOwner,
            PlayerName = me?.Name,
            Score = me?.Score,
            PlayerCount = match.Players.Count,
            Outcome = outcome?.Text ?? string.Empty,
            Result = me is null ? PlayerResult.None : outcome?.ResultFor(me.Id) ?? PlayerResult.None
        };
    }
}
