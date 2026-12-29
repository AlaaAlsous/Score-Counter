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

    public static List<GamePlayer> Ranking(GameMatch match) =>
        match.HighScoreWins && !IsLeekha(match)
            ? match.Players.OrderByDescending(p => p.Score).ToList()
            : match.Players.OrderBy(p => p.Score).ToList();

    public static LeekhaResult LeekhaTeams(GameMatch match)
    {
        var teams = match.Players.Select(TeamNumber).Distinct().Order().ToList();
        if (teams.Count == 0)
            return new LeekhaResult { Message = "There are no teams yet." };

        var bustedTeams = teams.Where(t => match.Players.Any(p => TeamNumber(p) == t && p.Score >= LeekhaLimit)).ToList();

        if (bustedTeams.Count == 0)
            return new LeekhaResult { Message = "No team has reached 101 points!" };

        if (bustedTeams.Count == 1)
        {
            var loser = bustedTeams[0];
            var winner = teams.FirstOrDefault(t => t != loser);
            return new LeekhaResult
            {
                WinnerTeams = winner == 0 ? new List<int>() : new List<int> { winner },
                Message = winner == 0
                    ? $"Team {loser} reached 101 and loses."
                    : $"Team {loser} reached 101 and loses — Team {winner} wins!"
            };
        }

        int Total(int team) => match.Players.Where(p => TeamNumber(p) == team).Sum(p => p.Score);
        var minTotal = bustedTeams.Min(Total);
        var tiedTeams = bustedTeams.Where(t => Total(t) == minTotal).ToList();
        return new LeekhaResult
        {
            WinnerTeams = tiedTeams,
            Message = tiedTeams.Count > 1
                ? $"Several teams reached 101 and tied at {minTotal} points - it's a draw!"
                : $"Several teams reached 101 - Team {tiedTeams[0]} wins with the lowest total ({minTotal} points)."
        };
    }

    public static MatchOutcome Outcome(GameMatch match)
    {
        if (IsLeekha(match) && !match.TwoTeamMode)
        {
            var losers = match.Players.Where(p => p.Score >= LeekhaLimit).ToList();
            if (losers.Count == 0) return NoWinner;

            var others = match.Players.Except(losers).Select(p => p.Id).ToList();
            return new MatchOutcome($"Lost: {string.Join(" & ", losers.Select(p => p.Name))}", others);
        }

        if (IsLeekha(match))
            return TeamOutcome(match, LeekhaTeams(match).WinnerTeams);

        if (match.TwoTeamMode && match.MaxScore != 41 && match.Players.Select(TeamNumber).Distinct().Count() > 1)
            return TeamOutcome(match, WinningTeams(match).Select(t => t.Team).ToList());

        var winners = WinningPlayers(match);
        return winners.Count == 0
            ? NoWinner
            : new MatchOutcome(WinnerText(winners.Select(p => p.Name).ToList()), winners.Select(p => p.Id).ToList(), winners.Count > 1);
    }

    private const int LeekhaLimit = 101;

    private static bool IsLeekha(GameMatch match) => match.MaxScore == LeekhaLimit;

    private static readonly MatchOutcome NoWinner = new("No winner", [], IsDecided: false);

    private static MatchOutcome TeamOutcome(GameMatch match, List<int> teams) =>
        teams.Count == 0
            ? NoWinner
            : new MatchOutcome(
                WinnerText(teams.Select(t => $"Team {t}").ToList()),
                match.Players.Where(p => teams.Contains(TeamNumber(p))).Select(p => p.Id).ToList(),
                teams.Count > 1);

    private static string WinnerText(List<string> names) =>
        $"{(names.Count > 1 ? "Draw" : "Winner")}: {string.Join(" & ", names)}";

    // In 41 mode a team can only win when none of its players is below zero.
    public static bool CanWin(GameMatch match, GamePlayer player) =>
        !match.TwoTeamMode || match.MaxScore != 41 ||
        match.Players.Where(p => TeamNumber(p) == TeamNumber(player)).All(p => p.Score >= 0);

    public static int TeamNumber(GamePlayer player) => Math.Max(1, player.Team);

    private static int Best(GameMatch match, IEnumerable<int> scores) =>
        match.HighScoreWins ? scores.Max() : scores.Min();
}

public record TeamScore(int Team, int Score);
