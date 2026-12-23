using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Shared;

namespace Backend.Database;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options) { }

    public DbSet<GameMatch> Matches { get; set; }
    public DbSet<GamePlayer> Players { get; set; }
    public DbSet<ScoreEntry> ScoreEntries { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder
            .Entity<GameMatch>()
            .Property(m => m.OriginalPlayerNames)
            .HasConversion(
                v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                v => ParseNames(v)
            )
            .Metadata.SetValueComparer(
                new ValueComparer<List<string>>(
                    (c1, c2) => (c1 ?? new()).SequenceEqual(c2 ?? new()),
                    c => c.Aggregate(0, (a, v) => HashCode.Combine(a, v.GetHashCode())),
                    c => c.ToList()
                )
            );
    }

    // Matches saved before the names were stored as JSON have them separated by commas.
    private static List<string> ParseNames(string value)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(value) ?? new();
        }
        catch (JsonException)
        {
            return value.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        }
    }
}
