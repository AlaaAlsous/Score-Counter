namespace Backend.Database;

// A table of its own, because DatabaseSetup cannot add columns to AppSettings.
public class StorageLimits
{
    public const int SingleId = 1;

    private const long Megabyte = 1024 * 1024;

    public int Id { get; set; } = SingleId;
    public long PerUserBytes { get; set; } = 50 * Megabyte;
    public long TotalBytes { get; set; } = 5120 * Megabyte;
}
