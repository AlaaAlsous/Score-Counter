namespace Shared;

public class RoundPlayerDto
{
    public Guid PlayerId { get; set; }

    // 41
    public int Bid { get; set; }
    public bool Made { get; set; }

    // Leekha
    public int Hearts { get; set; }
    public bool HasQueen { get; set; }
    public bool HasTen { get; set; }
}

public class RoundRequestDto
{
    public int Number { get; set; }
    public List<RoundPlayerDto> Players { get; set; } = new();
}

public class RoundScoreDto : RoundPlayerDto
{
    public int Points { get; set; }
    public Guid? EntryId { get; set; }
}

public class RoundDto
{
    public int Number { get; set; }
    public List<RoundScoreDto> Scores { get; set; } = new();
}
