namespace Shared;

public class LeekhaResult
{
    public List<int> WinnerTeams { get; set; } = new();
    public bool HasWinner => WinnerTeams.Count > 0;
    public bool IsDraw => WinnerTeams.Count > 1;
    public string Message { get; set; } = string.Empty;
}
