namespace Backend.Database;

public class PlayerLink
{
    public Guid PlayerId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string GameMatchId { get; set; } = string.Empty;
}
