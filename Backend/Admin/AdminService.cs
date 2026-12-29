using System.Text.Json;
using Backend.Database;
using Backend.Services;
using Microsoft.EntityFrameworkCore;

namespace Backend.Admin;

public class AdminService
{
    public const string UnsupportedError = "unsupported";
    public const string InvalidError = "invalid_request";

    private const int MaxInvites = 100;
    private static readonly TimeSpan InviteLifetime = TimeSpan.FromDays(7);
    private static readonly TimeSpan NewAccountPeriod = TimeSpan.FromDays(7);

    private readonly AppDbContext _db;
    private readonly Registration _registration;
    private readonly AccountRemoval _removal;
    private readonly Storage _storage;

    public AdminService(AppDbContext db, Registration registration, AccountRemoval removal, Storage storage)
    {
        _db = db;
        _registration = registration;
        _removal = removal;
        _storage = storage;
    }

    public async Task<AdminStatus> GetStatus()
    {
        var newSince = DateTime.UtcNow - NewAccountPeriod;
        var use = await _storage.GetUse();
        return new AdminStatus(
            await GetSettings(),
            new AdminUsage(
                await _db.Users.CountAsync(),
                await _db.Users.CountAsync(u => u.CreatedAt >= newSince),
                use.Total,
                use.PerUser.Values.DefaultIfEmpty().Max(),
                await _db.Matches.CountAsync()));
    }

    // Saves all of the changes, or none of them.
    public async Task<(AdminSettings? Settings, string? Error)> ChangeSettings(JsonElement changes)
    {
        if (changes.ValueKind != JsonValueKind.Object) return (null, InvalidError);

        string? mode = null;
        long? perUser = null;
        long? total = null;
        foreach (var change in changes.EnumerateObject())
        {
            var value = change.Value;
            switch (change.Name)
            {
                case "registration":
                    if (value.ValueKind != JsonValueKind.String || !RegistrationMode.IsValid(value.GetString())) return (null, InvalidError);
                    mode = value.GetString();
                    break;
                case "storagePerUserBytes" or "storageTotalBytes":
                    if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var bytes) || bytes <= 0) return (null, InvalidError);
                    if (change.Name == "storagePerUserBytes") perUser = bytes;
                    else total = bytes;
                    break;
                default:
                    return (null, UnsupportedError);
            }
        }

        var limits = await _storage.GetLimits();
        var changesLimits = perUser is not null || total is not null;
        perUser ??= limits.PerUserBytes;
        total ??= limits.TotalBytes;
        if (changesLimits && perUser > total) return (null, InvalidError);

        await _db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var transaction = await _db.Database.BeginTransactionAsync();
            if (mode is not null) await _registration.SetMode(mode);
            if (changesLimits) await _storage.SetLimits(perUser.Value, total.Value);
            await transaction.CommitAsync();
        });
        return (await GetSettings(), null);
    }

    private async Task<AdminSettings> GetSettings()
    {
        var limits = await _storage.GetLimits();
        return new AdminSettings(await _registration.GetMode(), limits.PerUserBytes, limits.TotalBytes);
    }

    public Task<List<AdminInvite>> GetInvites() =>
        _db.Invites
            .OrderByDescending(i => i.CreatedAt)
            .Take(MaxInvites)
            .Select(i => new AdminInvite(i.Id, i.Note, i.CreatedAt, i.ExpiresAt, i.UsedAt))
            .ToListAsync();

    public async Task<AdminInviteCreated?> CreateInvite(JsonElement request)
    {
        if (request.ValueKind != JsonValueKind.Object) return null;

        var note = string.Empty;
        if (request.TryGetProperty("note", out var value))
        {
            if (value.ValueKind != JsonValueKind.String) return null;
            note = value.GetString()!.Trim();
        }

        // PostgreSQL cannot store the null character.
        if (note.Length > Invite.MaxNoteLength || note.Contains('\0')) return null;

        var code = InviteCode.New();
        var now = DateTime.UtcNow;
        var invite = new Invite
        {
            Id = Guid.CreateVersion7(),
            CodeHash = InviteCode.Hash(code),
            Note = note,
            CreatedAt = now,
            ExpiresAt = now + InviteLifetime
        };
        _db.Invites.Add(invite);
        await _db.SaveChangesAsync();
        return new AdminInviteCreated(code, invite.ExpiresAt);
    }

    public Task DeleteInvite(Guid id) => _db.Invites.Where(i => i.Id == id).ExecuteDeleteAsync();

    public async Task<List<AdminAccount>> GetAccounts()
    {
        var use = await _storage.GetUse();
        return await _db.Users
            .OrderByDescending(u => u.CreatedAt).ThenByDescending(u => u.Id)
            .Select(u => new AdminAccount(u.Id, u.Email!, u.CreatedAt, use.UsedBy(u.Id)))
            .ToListAsync();
    }

    public Task DeleteAccount(string id) => _removal.Delete(id);
}
