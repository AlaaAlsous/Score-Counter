namespace Shared;

public static class MatchResults
{
    public static List<GamePlayer> WinningPlayers(GameMatch match)
    {
        var candidates = match.Players.Where(p => CanWin(match, p)).ToList();
        if (candidates.Count == 0) return [];

        var best = Best(match, candidates.Select(p => p.Score));
        return candidates.Where(p => p.Score == best).ToList();
    }

    public static List<TeamScore> WinningTeams(GameMatch match)
    {
        var teams = match.Players
            .GroupBy(TeamNumber)
            .Select(g => new TeamScore(g.Key, g.Sum(p => p.Score)))
            .OrderBy(t => t.Team)
            .ToList();
        if (teams.Count == 0) return [];

        var best = Best(match, teams.Select(t => t.Score));
        return teams.Where(t => t.Score == best).ToList();
    }

    // In 41 mode a team can only win when none of its players is below zero.
    public static bool CanWin(GameMatch match, GamePlayer player) =>
        !match.TwoTeamMode || match.MaxScore != 41 ||
        match.Players.Where(p => TeamNumber(p) == TeamNumber(player)).All(p => p.Score >= 0);

    public static int TeamNumber(GamePlayer player) => Math.Max(1, player.Team);

    private static int Best(GameMatch match, IEnumerable<int> scores) =>
        match.HighScoreWins ? scores.Max() : scores.Min();
}

public record TeamScore(int Team, int Score);
