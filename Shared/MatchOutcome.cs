namespace Shared;

public enum PlayerResult
{
    None,
    Won,
    Draw,
    Lost
}

public record MatchOutcome(string Text, List<Guid> WinnerIds, bool IsDraw = false, bool IsDecided = true)
{
    public PlayerResult ResultFor(Guid playerId)
    {
        if (!IsDecided) return PlayerResult.None;
        if (!WinnerIds.Contains(playerId)) return PlayerResult.Lost;
        return IsDraw ? PlayerResult.Draw : PlayerResult.Won;
    }
}
