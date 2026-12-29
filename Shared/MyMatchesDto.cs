namespace Shared;

public class MyMatchesDto
{
    public List<MyMatchDto> Matches { get; set; } = new();
    public bool HasMore { get; set; }
}

public class MyMatchDto
{
    public string Id { get; set; } = string.Empty;
    public string GameName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public bool IsFinished { get; set; }
    public bool IsOwner { get; set; }
    public string? PlayerName { get; set; }
    public int? Score { get; set; }
    public int PlayerCount { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public PlayerResult Result { get; set; }
}

public class MatchLinksDto
{
    public Guid? MyPlayerId { get; set; }
    public List<Guid> LinkedPlayerIds { get; set; } = new();
}
