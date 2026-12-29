using Shared;
using Xunit;

namespace Tests;

public class MatchResultsTests
{
    [Theory]
    [InlineData(true, "Bo")]
    [InlineData(false, "Anna")]
    public void WinningPlayers_FollowsTheGoalOfTheGame(bool highScoreWins, string expected)
    {
        var match = Match(highScoreWins, ("Anna", 3, 1), ("Bo", 50, 1));

        Assert.Equal([expected], MatchResults.WinningPlayers(match).Select(p => p.Name));
    }

    [Fact]
    public void WinningPlayers_ReturnsEveryoneInADraw()
    {
        var match = Match(true, ("Anna", 7, 1), ("Bo", 7, 1), ("Cia", 2, 1));

        Assert.Equal(["Anna", "Bo"], MatchResults.WinningPlayers(match).Select(p => p.Name));
    }

    [Theory]
    [InlineData(true, 2, 18)]
    [InlineData(false, 1, 15)]
    public void WinningTeams_ComparesTeamTotals(bool highScoreWins, int team, int score)
    {
        var match = Match(highScoreWins, ("Anna", 15, 1), ("Bo", 9, 2), ("Cia", 0, 1), ("Dan", 9, 2));

        Assert.Equal([new TeamScore(team, score)], MatchResults.WinningTeams(match));
    }

    [Fact]
    public void WinningTeams_ReturnsAllTeamsInADraw()
    {
        var match = Match(true, ("Anna", 5, 1), ("Bo", 5, 2));

        Assert.Equal([1, 2], MatchResults.WinningTeams(match).Select(t => t.Team));
    }

    [Theory]
    [InlineData(41, 1, 20, 5, true, "Winner: Team 1")]
    [InlineData(41, 0, 20, 5, false, "Winner: Team 2")]
    [InlineData(40, 1, 20, 5, false, "Winner: Team 1")]
    [InlineData(41, 5, 41, 4, true, "Winner: Team 1")]
    [InlineData(41, 5, 41, 5, false, "Draw: Team 1 & Team 2")]
    public void Outcome_In41Mode_NeedsAPartnerAboveZero(int anna, int cia, int bo, int dan, bool isDecided, string text)
    {
        var match = Match(true, ("Anna", anna, 1), ("Bo", bo, 2), ("Cia", cia, 1), ("Dan", dan, 2));
        match.MaxScore = 41;
        match.TwoTeamMode = true;

        Assert.Equal(isDecided, MatchResults.IsDecided(match));
        Assert.Equal(text, MatchResults.Outcome(match).Text);
        Assert.Equal(MatchResults.Outcome(match).ResultFor(match.Players[0].Id), MatchResults.Outcome(match).ResultFor(match.Players[2].Id));
    }

    [Fact]
    public void WinningPlayers_In41Mode_SkipsTeamsWithANegativePlayer()
    {
        var match = Match(true, ("Anna", 41, 1), ("Bo", 20, 2), ("Cia", -1, 1), ("Dan", 10, 2));
        match.MaxScore = 41;
        match.TwoTeamMode = true;

        Assert.Equal(["Bo"], MatchResults.WinningPlayers(match).Select(p => p.Name));
    }

    [Fact]
    public void NoPlayers_GivesNoWinner()
    {
        var match = Match(true);

        Assert.Empty(MatchResults.WinningPlayers(match));
        Assert.Empty(MatchResults.WinningTeams(match));
    }

    [Theory]
    [InlineData(null, false, "Winner: Bo", PlayerResult.Lost)]
    [InlineData(null, true, "Winner: Team 1", PlayerResult.Won)]
    [InlineData(101, false, "Lost: Bo", PlayerResult.Won)]
    [InlineData(101, true, "Winner: Team 1", PlayerResult.Won)]
    public void Outcome_FollowsTheModeOfTheMatch(int? maxScore, bool teams, string text, PlayerResult forAnna)
    {
        var match = Match(true, ("Anna", 90, 1), ("Bo", 102, 2), ("Cia", 60, 1), ("Dan", 10, 2));
        match.MaxScore = maxScore;
        match.TwoTeamMode = teams;

        var outcome = MatchResults.Outcome(match);

        Assert.Equal(text, outcome.Text);
        Assert.Equal(forAnna, outcome.ResultFor(match.Players[0].Id));
    }

    [Theory]
    [InlineData(true, null, "Bo")]
    [InlineData(false, null, "Anna")]
    [InlineData(true, 101, "Anna")]
    public void Ranking_PutsTheBestFirst(bool highScoreWins, int? maxScore, string first)
    {
        var match = Match(highScoreWins, ("Anna", 3, 1), ("Bo", 105, 1));
        match.MaxScore = maxScore;

        Assert.Equal(first, MatchResults.Ranking(match)[0].Name);
    }

    [Fact]
    public void Outcome_WithoutAWinner_IsNotALoss()
    {
        var match = Match(true, ("Anna", 90, 1), ("Bo", 20, 2));
        match.MaxScore = 101;

        Assert.Equal(PlayerResult.None, MatchResults.Outcome(match).ResultFor(match.Players[0].Id));
    }

    private static GameMatch Match(bool highScoreWins, params (string Name, int Score, int Team)[] players) => new()
    {
        HighScoreWins = highScoreWins,
        Players = players.Select(p => new GamePlayer { Name = p.Name, Score = p.Score, Team = p.Team }).ToList()
    };
}
