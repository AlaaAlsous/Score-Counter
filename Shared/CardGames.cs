namespace Shared;

public static class CardGames
{
    public const int FortyOne = 41;
    public const int Leekha = 101;
    public const int MinBidTotal = 11;
    public const int Tricks = 13;
    public const int Hearts = 13;
    public const int QueenPoints = 13;
    public const int TenPoints = 10;

    public static readonly IReadOnlyDictionary<int, int> BidPoints = new SortedDictionary<int, int>
    {
        [2] = 2, [3] = 3, [4] = 4, [5] = 10, [6] = 12, [7] = 14, [8] = 16, [9] = 27
    };

    public static bool IsCardGame(GameMatch match) => match.MaxScore is FortyOne or Leekha;

    public static int Points(GameMatch match, RoundPlayerDto player)
    {
        if (match.MaxScore == Leekha)
            return player.Hearts + (player.HasQueen ? QueenPoints : 0) + (player.HasTen ? TenPoints : 0);

        var points = BidPoints.GetValueOrDefault(player.Bid);
        return player.Made ? points : -points;
    }

    public static string? Check(GameMatch match, IReadOnlyCollection<RoundPlayerDto> players)
    {
        if (!IsCardGame(match)) return "Only 41 and Leekha have rounds.";
        if (match.Players.Count == 0 || players.Count != match.Players.Count || !match.Players.All(p => players.Any(r => r.PlayerId == p.Id)))
            return "Every player must be in the round once.";
        return match.MaxScore == Leekha ? CheckLeekha(players) : CheckBids(players);
    }

    private static string? CheckBids(IReadOnlyCollection<RoundPlayerDto> players)
    {
        if (players.Any(p => !BidPoints.ContainsKey(p.Bid))) return "Choose a bid for every player.";
        if (players.Sum(p => p.Bid) < MinBidTotal) return $"The bids must be at least {MinBidTotal} together. Deal the cards again.";
        if (players.Where(p => p.Made).Sum(p => p.Bid) > Tricks) return $"There are only {Tricks} tricks, so all of these players cannot have made their bids.";
        return null;
    }

    private static string? CheckLeekha(IReadOnlyCollection<RoundPlayerDto> players)
    {
        if (players.Count(p => p.HasQueen) != 1) return "Choose one player who took the queen of spades.";
        if (players.Count(p => p.HasTen) != 1) return "Choose one player who took the 10 of diamonds.";
        if (players.Any(p => p.Hearts is < 0 or > Hearts) || players.Sum(p => p.Hearts) != Hearts) return $"The hearts must be {Hearts} together.";
        return null;
    }
}
