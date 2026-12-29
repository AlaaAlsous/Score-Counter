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

    public AdminService(AppDbContext db, Registration registration, AccountRemoval removal)
    {
        _db = db;
        _registration = registration;
        _removal = removal;
    }

    public async Task<AdminStatus> GetStatus()
    {
        var newSince = DateTime.UtcNow - NewAccountPeriod;
        return new AdminStatus(
            new AdminSettings(await _registration.GetMode()),
            new AdminUsage(
                await _db.Users.CountAsync(),
                await _db.Users.CountAsync(u => u.CreatedAt >= newSince),
                await _db.Matches.CountAsync()));
    }

    public async Task<(AdminSettings? Settings, string? Error)> ChangeSettings(JsonElement changes)
    {
        if (changes.ValueKind != JsonValueKind.Object) return (null, InvalidError);

        string? mode = null;
        foreach (var change in changes.EnumerateObject())
        {
            if (change.Name != "registration") return (null, UnsupportedError);
            if (change.Value.ValueKind != JsonValueKind.String || !RegistrationMode.IsValid(change.Value.GetString()))
                return (null, InvalidError);
            mode = change.Value.GetString();
        }

        if (mode is not null) await _registration.SetMode(mode);
        return (new AdminSettings(await _registration.GetMode()), null);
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

    public Task<List<AdminAccount>> GetAccounts() =>
        _db.Users
            .OrderByDescending(u => u.CreatedAt).ThenByDescending(u => u.Id)
            .Select(u => new AdminAccount(u.Id, u.Email!, u.CreatedAt, null))
            .ToListAsync();

    public Task DeleteAccount(string id) => _removal.Delete(id);
}
