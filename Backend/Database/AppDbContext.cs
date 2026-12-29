using System.Text.Json;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Shared;

namespace Backend.Database;

public class AppDbContext : IdentityUserContext<AppUser>, IDataProtectionKeyContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options) { }

    public DbSet<GameMatch> Matches { get; set; }
    public DbSet<GamePlayer> Players { get; set; }
    public DbSet<ScoreEntry> ScoreEntries { get; set; }
    public DbSet<PlayerLink> PlayerLinks { get; set; }
    public DbSet<MatchOwner> MatchOwners { get; set; }
    public DbSet<MatchRound> MatchRounds { get; set; }
    public DbSet<AppSettings> AppSettings { get; set; }
    public DbSet<StorageLimits> StorageLimits { get; set; }
    public DbSet<Invite> Invites { get; set; }
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<AppUser>().HasIndex(u => u.NormalizedEmail).HasDatabaseName("EmailIndex").IsUnique();

        modelBuilder.Entity<AppSettings>().Property(s => s.Id).ValueGeneratedNever();

        modelBuilder.Entity<StorageLimits>().Property(l => l.Id).ValueGeneratedNever();

        modelBuilder.Entity<Invite>(invite =>
        {
            invite.Property(i => i.CodeHash).HasMaxLength(32);
            invite.Property(i => i.Note).HasMaxLength(Invite.MaxNoteLength);
            invite.HasIndex(i => i.CodeHash).IsUnique();
        });

        modelBuilder.Entity<PlayerLink>(link =>
        {
            link.HasKey(l => l.PlayerId);
            link.HasIndex(l => new { l.UserId, l.GameMatchId }).IsUnique();
            link.HasIndex(l => l.GameMatchId);
            link.HasOne<GamePlayer>().WithOne().HasForeignKey<PlayerLink>(l => l.PlayerId).OnDelete(DeleteBehavior.Cascade);
            link.HasOne<AppUser>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MatchOwner>(owner =>
        {
            owner.HasKey(o => o.GameMatchId);
            owner.HasOne<GameMatch>().WithOne().HasForeignKey<MatchOwner>(o => o.GameMatchId).OnDelete(DeleteBehavior.Cascade);
            owner.HasOne<AppUser>().WithMany().HasForeignKey(o => o.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MatchRound>(round =>
        {
            round.HasKey(r => new { r.GameMatchId, r.Number });
            round.Property(r => r.Number).ValueGeneratedNever();
            round.HasOne<GameMatch>().WithMany().HasForeignKey(r => r.GameMatchId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GameMatch>(match =>
        {
            match.Ignore(m => m.OnlyOwnerEdits);
            match.Ignore(m => m.CanEdit);
        });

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
