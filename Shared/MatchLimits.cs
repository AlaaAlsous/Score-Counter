namespace Shared;

public static class MatchLimits
{
    public const int GameNameLength = 100;
    public const int PlayerNameLength = 50;
    public const int Players = 100;

    // The total of a full team must fit in an int.
    public const int Score = 10_000_000;
}
