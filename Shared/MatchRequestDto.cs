namespace Shared;

public class MatchRequestDto
{
    public string GameName { get; set; } = string.Empty;
    public bool HighScoreWins { get; set; } = true;
    public int MaxPlayers { get; set; } = 4;
    public bool PlayersLocked { get; set; } = false;
    public int StartScore { get; set; } = 0;
    public int? MaxScore { get; set; }
    public bool TwoTeamMode { get; set; } = false;
    public List<string>? PlayerNames { get; set; }
    public string? MyPlayerName { get; set; }
    public bool OnlyOwnerEdits { get; set; }
}
